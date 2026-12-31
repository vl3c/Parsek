using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Loops that leave the ground or a station, dock with other stations of the planet and come down on it (rules file
    /// section 5): the ship waits at each station for the next one, and then in its last orbit for the landing place.</summary>
    [Collection("Sequential")]
    public class LandingAfterStationsTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LandingAfterStationsTests()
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

        private static Stop Pad => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop K => Stop.Station("K", "Kerbin", 200e3);
        private static Stop L => Stop.Station("L", "Kerbin", 350e3);

        private static readonly Dictionary<string, Func<Stop[]>> Flights = new Dictionary<string, Func<Stop[]>>
        {
            ["two stations"] = () => new[] { Pad, K, L, Pad },
            ["the higher one first"] = () => new[] { Pad, L, K, Pad },
            ["three stations"] = () => new[] { Pad, K, L, Stop.Station("M", "Kerbin", 120e3), Pad },
            ["back at the first one"] = () => new[] { Pad, K, L, Stop.Again("K"), Pad },
            ["to another place"] = () => new[] { Pad, K, L, Stop.Ground("Kerbin", 0.0, 50.0) },
            ["to a base"] = () => new[] { Pad, K, L, Stop.AtBase("G", "Kerbin", 0.0, 60.0) },
            ["docked at the start"] = () => new[] { K, L, Pad },
            ["docked after a low orbit"] = () => new[] { Stop.Orbit("Kerbin", 100e3, 2), K, L, Pad },
            ["docked, three stations"] = () => new[] { K, L, Stop.Station("M", "Kerbin", 600e3), Pad },
            ["docked, back at the first one"] = () => new[] { K, L, Stop.Again("K"), Pad },
            ["docked, to a base"] = () => new[] { K, L, Stop.AtBase("G", "Kerbin", 0.0, 60.0) },
            ["docked, tilted stations"] = () => new[] { Stop.Station("K", "Kerbin", 200e3, 5.0), Stop.Station("L", "Kerbin", 350e3, 5.0), Pad },
            ["a tilted last orbit"] = () => new[] { Pad, K, L, Stop.Orbit("Kerbin", 300e3, 2, 20.0), Pad },
        };

        public static IEnumerable<object[]> FlightNames => Flights.Keys.Select(k => new object[] { k });

        private LoopFlight Play(string flight) => Play(Flights[flight]());

        private LoopFlight Play(Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "landing-after-stations";
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: a way down flown at once after the waits at the stations, when its place has turned on (353 to 1,195 km
        // beside it), and a coast from the last station that joins the recorded path only at the wait: the ship circled on
        // the wrong orbit and jumped up to 116 km as the wait ended. Docked at the start: a loop no station timed, which missed the
        // second one by up to 1,900 km. To a base: docked time left out there, which kept the flight from being timed to the second.
        [Theory]
        [MemberData(nameof(FlightNames))]
        public void EveryDockAndTheLandingAreExact_AndNothingJumps(string flight)
        {
            AuditResult audit = RuleAudit.Run(Play(flight), 3);
            Assert.Equal(3, audit.Launches.Count);
            Assert.NotEmpty(audit.Of(LoopEventKind.Landing));
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            Assert.InRange(audit.WorstJump, 0.0, 20.0);
            Assert.Contains(log, x => x.Contains("[Mission]") && (x.Contains("landing after its stations: [landingWait=") || x.Contains(" on landing=[at=")));
        }

        // catches: the wait for the landing read as one before the first dock: the coast to that station was no longer aimed, and the
        // ship slid over to it from up to 29 km away in the last minutes.
        [Theory]
        [InlineData(3.0)]
        [InlineData(5.0)]
        public void TheWayToATiltedFirstStation_IsStillAimed(double tilt)
        {
            LoopFlight l = Play(new[] { Pad, Stop.Station("K", "Kerbin", 200e3, tilt), Stop.Station("L", "Kerbin", 350e3, tilt), Pad });
            Assert.True(l.Unit.RelaunchSchedule.LandsAfterItsStations);
            AuditResult audit = RuleAudit.Run(l, 4);
            AuditRow[] first = audit.Of(LoopEventKind.Dock).Where(d => d.Event.Member == audit.Of(LoopEventKind.Dock).First().Event.Member).ToArray();
            Assert.Equal(4, first.Length);
            var probe = new ReplayProbe(world, l.Units, l.Committed, l.Unit);
            foreach (AuditRow dock in first)
            {
                double ut = dock.LiveUT - 200.0;
                ProbeGhost ship = Assert.Single(probe.Flight(ut), g => g.Member == dock.Event.Member && g.Cycle == dock.Launch);
                Assert.InRange((ship.Pos - world.StationPos(dock.Event.StationPid, ut)).magnitude, 0.0, 5000.0);
            }
        }

        // catches: the ship of a loop that ran at the update made to wait, or put elsewhere, in the middle of its flight.
        [Theory]
        [InlineData("two stations", 0.4)]
        [InlineData("two stations", 0.8)]
        [InlineData("three stations", 0.8)]
        public void TheShipUnderWay_FinishesAsItStarted_AndTheNextOneWaits(string flight, double updatedAt)
        {
            LoopFlight l = Play(flight);
            double onUT = l.Mission.LoopAnchorUT, span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT, savedByThisBuild: false);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            Assert.False(before.Unit.EarlierRun.Unit.RelaunchSchedule?.LandsAfterItsStations == true);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), endUT = leftUT + 10.0;
            while (FirstPassLandingTests.ShipsAt(before, endUT).Count > 0 && endUT < leftUT + 20.0 * span)
                endUT += 20.0;
            double lasts = endUT - leftUT, updatedUT = leftUT + updatedAt * lasts;
            Assert.InRange(lasts, 0.9 * span, 10.0 * span);
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < endUT - 30.0; ut += lasts / 23.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Equal(was, Assert.Single(FirstPassLandingTests.ShipsAt(after, ut).Values), 0);
            }
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= endUT - 30.0);
            Assert.True(after.Unit.RelaunchSchedule.LandsAfterItsStations);
        }

        // catches: the ships of such a loop, which 1.0.6 let fly side by side, moved or dropped at the update.
        [Theory]
        [InlineData("docked at the start", 0.41)]
        [InlineData("docked at the start", 0.81)]
        [InlineData("docked, tilted stations", 0.81)]
        [InlineData("docked, to a base", 0.91)]
        public void ShipsUnderWaySideBySide_FinishAsTheyStarted(string flight, double updatedAt)
        {
            LoopFlight l = Play(flight);
            double onUT = l.Mission.LoopAnchorUT, span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, updatedUT = onUT + (3.0 + updatedAt) * span;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT, savedByThisBuild: false);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT), after = At(updatedUT, updatedUT);
            Assert.True(after.Unit.RelaunchSchedule.LandsAfterItsStations);
            SortedDictionary<long, double> underWay = FirstPassLandingTests.ShipsAt(before, updatedUT);
            Assert.True(underWay.Count > 1, "under way: " + underWay.Count);
            int seen = 0;
            for (double ut = updatedUT + 1.0; ut < updatedUT + span; ut += span / 23.0)
            {
                SortedDictionary<long, double> was = FirstPassLandingTests.ShipsAt(before, ut), now = FirstPassLandingTests.ShipsAt(after, ut);
                string at = $"at update+{ut - updatedUT}: was {string.Join(",", was.Keys)} now {string.Join(",", now.Keys)} left {string.Join(",", underWay.Keys)}";
                foreach (long ship in underWay.Keys.Where(was.ContainsKey))
                {
                    Assert.True(now.TryGetValue(ship, out double shown), at);
                    Assert.Equal(was[ship], shown, 0);
                    seen++;
                }
            }
            Assert.True(seen > 20, "seen: " + seen + " of " + underWay.Count);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= after.Unit.EarlierRun.UntilUT);
        }

        // catches: the wait for the landing counted by the stations' recorded laps when a push of up to 5 m/s made them longer.
        [Theory]
        [InlineData("two stations")]
        [InlineData("three stations")]
        [InlineData("docked at the start")]
        [InlineData("docked, three stations")]
        public void WithItsStationsPushed_TheLandingIsExactToo(string flight)
        {
            LoopFlight l = Play(flight);
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, l.NowUT, 5.0, 0.0, 0.0);
            LoopFlight.ForgetBuilds();
            l.Rebuild();
            Assert.True(l.Unit.RelaunchSchedule.LandsAfterItsStations);
            AuditResult audit = RuleAudit.Run(l, 3);
            Assert.Equal(3, audit.Launches.Count);
            Assert.NotEmpty(audit.Of(LoopEventKind.Landing));
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            Assert.InRange(audit.WorstJump, 0.0, 20.0);
        }

        // catches: the calculated check calling it a fault that the map shows only the station while the ship is docked at it, and
        // passing a map that hides the ship at any other time.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheMapShowsTheStationAlone_WhileTheShipIsDocked(bool docked)
        {
            LoopFlight l = Play("two stations");
            if (!docked)
                l.Planted = (g, live) =>
                {
                    g.Held = false;
                    g.Approach = StationApproachStretch.None;
                    return g;
                };
            List<CheckFinding> map = LoopCheck.Run(l, 2).Of("A9").ToList();
            Assert.Contains(map, x => x.Verdict == (docked ? CheckVerdict.Accepted : CheckVerdict.Fault) && x.What.Contains("the map hides a ship"));
            Assert.True(!docked == map.Any(x => x.Verdict == CheckVerdict.Fault), string.Join("\n", map.Select(x => x.Verdict + " " + x.What + " recorded " + x.RecordedUT + " live " + x.LiveUT)));
        }

        // catches: a route that ends at its last station made to wait for a landing it never flies.
        [Fact]
        public void ARouteThatEndsAtItsSecondStation_WaitsForNoLanding()
        {
            LoopFlight route = Play("two stations").AsRoute();
            Assert.True(route.Refusal == null, route.Refusal);
            Assert.False(route.Unit.RelaunchSchedule.LandsAfterItsStations);
        }
    }
}
