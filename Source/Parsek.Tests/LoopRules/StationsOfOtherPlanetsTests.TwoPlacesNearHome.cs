using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // Loops and routes that dock or land twice near home before they go on to another planet: at one moon, on its ground and
    // at a station round it, or at a station of a moon and one of its planet (ClimbToStation, docs/dev/route-and-loop-rules.md
    // sections 9 and 10; todo LOOP-STOP-NEAR-HOME-BEFORE-ANOTHER-PLANET).
    public partial class StationsOfOtherPlanetsTests
    {
        private static double LowAt(string body)
            => body == "Mun" ? 30e3 : body == "Minmus" ? 20e3 : body == "Ike" ? 25e3 : body == "Gilly" ? 10e3
                : body == "Bop" ? 30e3 : body == "Pol" ? 15e3 : body == "Laythe" ? 100e3 : 50e3;

        private static double HighAt(string planet)
            => planet == "Jool" ? 3000e3 : planet == "Eve" ? 150e3 : planet == "Duna" ? 100e3 : 200e3;

        // The two stops near home, first and second, then a station of another planet. tilt, stretch: of the station at the
        // moon; ofPlanet: of the planet's.
        private Stop[] TwoStops(string shape, string moon, double tilt, double stretch, double tiltOfPlanet = 0.0, double stretchOfPlanet = 0.0, double altitude = double.NaN)
        {
            string home = world.ParentOf(moon), to = home == "Kerbin" ? "Duna" : "Kerbin";
            Stop there = Station("M", moon, double.IsNaN(altitude) ? LowAt(moon) : altitude, tilt, stretch), high = Station("K", home, HighAt(home), tiltOfPlanet, stretchOfPlanet);
            Stop end = Station("D", to, HighAt(to), 0.0, 0.0);
            switch (shape)
            {
                case "station, ground": return new[] { there, Stop.Ground(moon), end };
                case "ground, station": return new[] { Stop.Ground(moon, 0.0, 30.0), there, end };
                case "station, base": return new[] { there, Stop.AtBase("B", moon), end };
                case "base, station": return new[] { Stop.Base(moon, 0.0, 30.0), there, end };
                case "moon, planet": return new[] { there, high, end };
                case "planet, moon": return new[] { high, there, end };
            }
            throw new ArgumentException(shape);
        }

        public static IEnumerable<object[]> TwoStopsAtAMoon()
        {
            foreach (string shape in new[] { "station, ground", "ground, station", "station, base", "base, station" })
                foreach (string moon in new[] { "Mun", "Minmus", "Ike", "Gilly" })
                    foreach (bool route in new[] { false, true })
                        yield return new object[] { shape, moon, 0.0, 0.0, route };
            foreach (string shape in new[] { "station, ground", "ground, station" })
                foreach (string moon in new[] { "Mun", "Ike", "Minmus", "Bop" })
                {
                    yield return new object[] { shape, moon, 2.0, 0.0, false };
                    yield return new object[] { shape, moon, 0.0, 0.01, false };
                }
            yield return new object[] { "station, ground", "Laythe", 0.0, 0.0, false };
            yield return new object[] { "ground, station", "Tylo", 0.0, 0.0, false };
            // Low enough for the burn beside the ground to count as an approach to it.
            yield return new object[] { "ground, station", "Mun", 0.0, 0.0, false, 9e3 };
        }

        [Theory]
        [MemberData(nameof(TwoStopsAtAMoon))]
        public void TwoStopsAtAMoonThenAnotherPlanet_EveryLaunchMeetsBothWithoutAJump(
            string shape, string moon, double tilt, double stretch, bool route, double altitude = double.NaN)
        {
            LoopFlight f = Fly(route, TwoStops(shape, moon, tilt, stretch, altitude: altitude));
            AuditResult audit = Audit(f, 6);
            // A route with no launch site on the moon begins at the station it loads at.
            Assert.True(f.Unit.MoonLaunch?.Climb != null || (route && shape == "ground, station"), "is not timed to both");
            NothingJumps(f, audit);
        }

        private void NothingJumps(LoopFlight f, AuditResult audit)
        {
            foreach (LoopEventKind kind in new[] { LoopEventKind.Dock, LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Liftoff })
                Assert.InRange(audit.Worst(kind), 0.0, 5.0);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        public static IEnumerable<object[]> OneStopAtTheMoonOneAtItsPlanet()
        {
            foreach (string shape in new[] { "moon, planet", "planet, moon" })
            {
                foreach (string moon in new[] { "Mun", "Ike" })
                    foreach (bool route in new[] { false, true })
                        yield return new object[] { shape, moon, 0.0, 0.0, 0.0, 0.0, route };
                yield return new object[] { shape, "Laythe", 0.0, 0.0, 0.0, 0.0, false };
                foreach (string moon in new[] { "Mun", "Ike" })
                {
                    yield return new object[] { shape, moon, 2.0, 0.0, 0.0, 0.0, false };
                    yield return new object[] { shape, moon, 0.0, 0.0, 2.0, 0.0, false };
                    yield return new object[] { shape, moon, 0.0, 0.01, 0.0, 0.0, false };
                    yield return new object[] { shape, moon, 0.0, 0.0, 0.0, 0.01, false };
                }
            }
        }

        [Theory]
        [MemberData(nameof(OneStopAtTheMoonOneAtItsPlanet))]
        public void AStationOfAMoonAndOneOfItsPlanet_EveryLaunchMeetsBothWithoutAJump(
            string shape, string moon, double tilt, double stretch, double tiltOfPlanet, double stretchOfPlanet, bool route)
        {
            LoopFlight f = Fly(route, TwoStops(shape, moon, tilt, stretch, tiltOfPlanet, stretchOfPlanet));
            AuditResult audit = Audit(f, 6);
            Assert.True(f.Unit.MoonLaunch?.Climb?.Moon == moon, "is not timed to both: " + log.LastOrDefault(l => l.Contains("keeps today")));
            NothingJumps(f, audit);
        }

        // The ship is on its way at every window, or every other, for as long as the player lets it loop: seldom met line-ups
        // of two stations and a moon, and the second ship that flies the windows between.
        [Theory]
        [InlineData("station, ground", "Mun")]
        [InlineData("ground, station", "Gilly")]
        [InlineData("moon, planet", "Mun")]
        [InlineData("moon, planet", "Ike")]
        [InlineData("planet, moon", "Mun")]
        [InlineData("planet, moon", "Ike")]
        public void OnManyLaunches_OfEveryShip_NothingJumps(string shape, string moon)
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            NothingJumps(f, Audit(f, ManyLaunches));
            for (int ship = 1; ship < f.Ships; ship++)
            {
                LoopFlight further = f.FurtherShip(ship);
                NothingJumps(further, Audit(further, ManyLaunches));
            }
        }

        private const int ManyLaunches = 14;

        // catches: two ships that line up seldom flown by one ship alone, which leaves every other window empty.
        [Theory]
        [InlineData("moon, planet")]
        [InlineData("planet, moon")]
        public void WhereTheTwoStationsLineUpSeldom_TwoShipsFlyEveryWindow(string shape)
        {
            LoopFlight f = Fly(false, TwoStops(shape, "Ike", 0.0, 0.0));
            Assert.Equal(2, f.Ships);
            double window = f.Unit.ReaimSchedule.Value.SynodicPeriodSeconds;
            double[] leaves = Enumerable.Range(0, 2).SelectMany(ship =>
            {
                GhostPlaybackLogic.LoopUnit unit = f.EveryShip[ship];
                return Enumerable.Range(0, 6).Select(k => unit.ReaimSchedule.Value.FirstDepartureUT + k * unit.CadenceSeconds);
            }).OrderBy(ut => ut).ToArray();
            for (int i = 1; i < leaves.Length; i++)
                Assert.InRange((leaves[i] - leaves[i - 1]) / window, 0.9, 1.1);
        }

        // Minmus and Gilly go round tilted, so a path turned with them finds them in place once in dozens of years.
        // catches: such a flight left without a word, or put off for that long.
        [Theory]
        [InlineData("moon, planet", "Minmus")]
        [InlineData("planet, moon", "Gilly")]
        public void WithATiltedMoon_AStationOfItAndOneOfItsPlanet_SaysWhyItIsNotTimed(string shape, string moon)
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            Assert.Null(f.Unit.MoonLaunch?.Climb);
            Assert.True(log.Exists(l => l.Contains("does not pass over the launch site as recorded") || l.Contains("passes too rarely")), "says nothing");
        }

        private const string First = "first", Second = "second";

        // The station of the two stops: the one the flight comes to first, or second.
        private uint PidOf(string shape, string which)
        {
            bool atTheMoon = which == First ? shape.StartsWith("moon") || shape.StartsWith("station") : shape.EndsWith("moon") || shape.EndsWith("station");
            string moon = world.StationPids.Select(p => world.StationBody(p)).Single(b => world.ParentOf(b) != "Sun");
            return world.StationPids.Single(p => world.StationBody(p) == (atTheMoon ? moon : world.ParentOf(moon)));
        }

        public static IEnumerable<object[]> StationsNearHome() => new[]
        {
            new object[] { "station, ground", First }, new object[] { "ground, station", Second }, new object[] { "moon, planet", First },
            new object[] { "moon, planet", Second }, new object[] { "planet, moon", First }, new object[] { "planet, moon", Second },
        };

        // catches: a loop that waits for a station that is gone, launches at other times because of it, or jumps.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void AStationNearHomeThatWasMovedOrLost_ALoopFliesOnTheSame(string shape, string which)
        {
            foreach (bool moved in new[] { true, false })
            {
                LoopFlight f = Fresh(false, TwoStops(shape, "Mun", 0.0, 0.0));
                string there = Launches(f);
                uint pid = PidOf(shape, which);
                Change(pid, moved);
                LoopFlight again = Again(f);
                Assert.Equal(there, Launches(again));
                AuditResult audit = Audit(again, 3);
                Assert.NotNull(again.Unit.MoonLaunch?.Climb);
                Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
                Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
                Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
                Assert.InRange(audit.Rows.Where(r => r.Event.StationPid != 0u && r.Event.StationPid != pid).Max(r => r.MissMeters), 0.0, 5.0);
            }
        }

        // The ship docks where the flight met the second station, and leaves from where the flight on begins. inLine: the launches
        // of the eight where the two places lie on one line with the planet and no orbit near the station's goes through both.
        // catches: a docked ship put kilometres away at the dock or at the undock.
        [Theory]
        [InlineData("moon, planet", "Ike", 0.0, 0.0, 0.0, 0.0, 1)]
        [InlineData("planet, moon", "Ike", 0.0, 0.0, 0.0, 0.0, 0)]
        [InlineData("moon, planet", "Mun", 2.0, 0.0, 2.0, 0.0, 0)]
        [InlineData("moon, planet", "Mun", 0.0, 0.01, 0.0, 0.01, 0)]
        [InlineData("planet, moon", "Mun", 2.0, 0.01, 2.0, 0.01, 0)]
        [InlineData("moon, planet", "Laythe", 0.0, 0.0, 0.0, 0.0, 1)]
        public void ASecondStationThatWasLost_LeavesTheDockedShipInItsPlace(
            string shape, string moon, double tilt, double stretch, double tiltOfPlanet, double stretchOfPlanet, int inLine)
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, tilt, stretch, tiltOfPlanet, stretchOfPlanet));
            Change(PidOf(shape, Second), false);
            LoopFlight gone = Again(f);
            Assert.NotNull(gone.Unit.MoonLaunch?.Climb);
            AuditResult audit = Audit(gone, 8);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.InRange(audit.Launches.Count(l => l.WorstJumpMeters >= Situations.JumpMeters), 0, inLine);
        }

        // A flight that comes from the ground of the planet itself, or of another moon, to the station at the moon is none that
        // goes up from that moon's ground (todo LOOP-STOP-NEAR-HOME-BEFORE-ANOTHER-PLANET lists it).
        // catches: the way there turned with the moon's ground, and jumps of several spheres at its edge.
        [Theory]
        [InlineData("pad", "Kerbin", "Mun")]
        [InlineData("base", "Kerbin", "Mun")]
        [InlineData("pad", "Kerbin", "Minmus")]
        [InlineData("base", "Duna", "Ike")]
        [InlineData("base", "Minmus", "Mun")]
        public void FromAnotherBodysGround_ToAStationAtAMoon_IsNoWayUpFromTheMoon(string start, string from, string moon)
        {
            string to = from == "Duna" ? "Kerbin" : "Duna";
            LoopFlight f = Fly(false, start == "pad" ? Pad(from) : Stop.Base(from, 0.0, 30.0), Station("M", moon, LowAt(moon), 0.0, 0.0),
                Station("D", to, HighAt(to), 0.0, 0.0), Stop.Ground(to));
            Assert.Null(f.Unit.MoonLaunch?.Climb);
        }

        private LoopFlight Fresh(bool route, params Stop[] stops)
        {
            RecordingStore.ResetForTesting();
            foreach (uint pid in world.StationPids.ToList())
                world.RemoveStation(pid);
            LoopFlight.ResetStores();
            return Fly(route, stops);
        }

        // catches: launches timed to where a station was recorded and not to where it is.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void AStationNearHomeThatIsLaterOnItsOrbit_IsMetWhereItIs(string shape, string which)
        {
            Fly(false, TwoStops(shape, "Mun", 0.0, 0.0));
            world.DriftStation(PidOf(shape, which), -400.0);
            LoopFlight later = LoopFlight.FromStore(world, "later").Loop();
            Assert.NotNull(later.Unit.MoonLaunch?.Climb);
            NothingJumps(later, Audit(later));
        }

        // catches: a unit kept as it was built although one of the two stations is somewhere else, a route that leaves without
        // it, and launches of a route that change because it was away for a while.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void ARoute_HoldsWhileAStationNearHomeIsAway_AndKeepsItsLaunches(string shape, string which)
        {
            LoopFlight f = Fly(true, TwoStops(shape, "Mun", 0.0, 0.0));
            uint pid = PidOf(shape, which);
            string before = Signature(f), there = Launches(f);
            OrbitSegment orbit = world.StationOrbit(pid);
            Change(pid, true);
            Assert.NotEqual(before, Signature(f));
            LoopFlight away = Again(f);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _), "does not hold");
            // A route that begins at the moon's one station is timed to nothing while that is away, and sends nothing either.
            if (f.Unit.MoonLaunch?.Climb != null)
                Assert.Equal(there, Launches(away));
            world.AddStation(pid, null, "back", orbit);
            Assert.Equal(before, Signature(f));
            LoopFlight back = Again(f);
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _), "still holds");
            Assert.Equal(there, Launches(back));
        }

        // catches: the ship on its way put at another place of its flight because one of the two was pushed a little.
        [Theory]
        [InlineData("station, ground", First, 0.002)]
        [InlineData("moon, planet", First, 0.002)]
        [InlineData("moon, planet", Second, 0.6)]
        [InlineData("planet, moon", First, 0.6)]
        [InlineData("planet, moon", Second, 0.002)]
        public void AStationNearHomePushedInMidRun_TheRunUnderWayIsFinished_ThenTheNextOnesMeetIt(string shape, string which, double share)
        {
            LoopFlight f = Fly(false, TwoStops(shape, "Mun", 0.0, 0.0));
            (double now, int member) = InTheSecondRun(f, share);
            var before = Drawn(f, member, now);
            OrbitSegment orbit = world.StationOrbit(PidOf(shape, which));
            orbit.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(PidOf(shape, which), null, "later", orbit);
            LoopFlight after = Again(f, now);
            Assert.Equal(before, Drawn(after, member, now));
            NothingJumps(after, Audit(after, 3));
        }

        // As the player loops it, with nothing unticked: the docked stay at the first station is in the loop.
        [Theory]
        [InlineData("station, ground")]
        [InlineData("moon, planet")]
        [InlineData("planet, moon")]
        public void WithTheDockedStayBeforeTheFirstUndockLeftIn_NothingJumps(string shape)
        {
            LoopFlight without = Fly(false, TwoStops(shape, "Mun", 0.0, 0.0));
            LoopFlight whole = LoopFlight.FromStore(world, "whole").Loop();
            Assert.True(whole.Unit.SpanStartUT < without.Unit.SpanStartUT, "the docked stay is not in the loop");
            Assert.NotNull(whole.Unit.MoonLaunch?.Climb);
            NothingJumps(whole, Audit(whole));
        }

        // In the mode the game builds every loop in, and with stations that go round the other way.
        [Theory]
        [InlineData("station, ground", 0.0, 0.0)]
        [InlineData("ground, station", 180.0, 0.0)]
        [InlineData("moon, planet", 0.0, 180.0)]
        [InlineData("moon, planet", 180.0, 0.0)]
        [InlineData("planet, moon", 180.0, 180.0)]
        [InlineData("planet, moon", 0.0, 0.0)]
        public void InTheGamesLandingMode_AndAgainstTheTurnOfTheMoon_NothingJumps(string shape, double tilt, double tiltOfPlanet)
        {
            Fly(false, TwoStops(shape, "Mun", tilt, 0.0, tiltOfPlanet));
            LoopFlight game = LoopFlight.FromStore(world, "game");
            game.Mode = ParsekSettings.LandingBodyAlignmentMode;
            game.Loop();
            Assert.NotNull(game.Unit.MoonLaunch?.Climb);
            NothingJumps(game, Audit(game));
        }
    }
}
