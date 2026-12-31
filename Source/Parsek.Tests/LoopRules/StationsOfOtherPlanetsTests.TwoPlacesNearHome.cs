using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
                foreach (string moon in new[] { "Mun", "Ike", "Minmus", "Gilly" })
                    foreach (bool route in new[] { false, true })
                        yield return new object[] { shape, moon, 0.0, 0.0, 0.0, 0.0, route };
                foreach (string moon in new[] { "Laythe", "Pol", "Bop" })
                    yield return new object[] { shape, moon, 0.0, 0.0, 0.0, 0.0, false };
                foreach (string moon in new[] { "Mun", "Ike", "Minmus", "Gilly" })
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
        [InlineData("moon, planet", "Minmus")]
        [InlineData("planet, moon", "Minmus")]
        [InlineData("moon, planet", "Gilly")]
        [InlineData("planet, moon", "Gilly")]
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

        // Minmus, Gilly, Pol and Bop go round tilted, so a path turned with them finds them in place once in dozens of years: there each
        // side is turned onto its own station, with one burn on the way between the two (AimedLeg).
        // catches: such a flight put off for that long, burns and corners past what is allowed, and the Mun's launches changed.
        [Theory]
        [InlineData("moon, planet", "Minmus", true)]
        [InlineData("planet, moon", "Minmus", true)]
        [InlineData("moon, planet", "Gilly", true)]
        [InlineData("planet, moon", "Gilly", true)]
        [InlineData("moon, planet", "Pol", true)]
        [InlineData("planet, moon", "Bop", true)]
        [InlineData("moon, planet", "Mun", false)]
        [InlineData("planet, moon", "Ike", false)]
        public void WithATiltedMoon_TheWayBetweenItAndItsPlanetIsAimed(string shape, string moon, bool aims)
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            ClimbToStation climb = f.Unit.MoonLaunch?.Climb;
            Assert.NotNull(climb);
            Assert.Equal(aims, climb.IsAimed);
            if (!aims)
                return;
            for (int k = 0; k < 6; k++)
            {
                string says = climb.DescribeWithLineUp(f.Unit.MoonLaunch.UndockShiftSeconds(k));
                Match asks = Regex.Match(says, @"burn=([0-9.]+) of ([0-9.]+)m/s, edge step=([0-9.]+) of ([0-9.]+)\]$");
                double Asked(int group) => double.Parse(asks.Groups[group].Value, IC);
                Assert.True(asks.Success && Asked(1) <= Asked(2) && Asked(3) <= Asked(4), "launch " + k + ": " + says);
            }
        }

        private const string First = "first", Second = "second";

        // The station of the two stops: the one the flight comes to first, or second.
        private uint PidOf(string shape, string which)
        {
            bool atTheMoon = which == First ? shape.StartsWith("moon") || shape.StartsWith("station") : shape.EndsWith("moon") || shape.EndsWith("station");
            string moon = world.StationPids.Select(p => world.StationBody(p)).Single(b => world.ParentOf(b) != "Sun");
            return world.StationPids.Single(p => world.StationBody(p) == (atTheMoon ? moon : world.ParentOf(moon)));
        }

        // At the Mun the way between a station of it and one of the planet turns as a whole, at Minmus and Gilly it is aimed.
        public static IEnumerable<object[]> StationsNearHome() => new[]
        {
            new object[] { "station, ground", First, "Mun" }, new object[] { "ground, station", Second, "Mun" },
        }.Concat(from moon in new[] { "Mun", "Minmus", "Gilly" } from shape in new[] { "moon, planet", "planet, moon" } from which in new[] { First, Second }
            select new object[] { shape, which, moon });

        // catches: a loop that waits for a station that is gone, launches at other times because of it, or jumps.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void AStationNearHomeThatWasMovedOrLost_ALoopFliesOnTheSame(string shape, string which, string moon)
        {
            foreach (bool moved in new[] { true, false })
            {
                LoopFlight f = Fresh(false, TwoStops(shape, moon, 0.0, 0.0));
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
        [InlineData("moon, planet", "Minmus", 0.0, 0.0, 0.0, 0.0, 0)]
        [InlineData("planet, moon", "Minmus", 2.0, 0.01, 2.0, 0.01, 0)]
        [InlineData("moon, planet", "Gilly", 0.0, 0.01, 2.0, 0.01, 0)]
        [InlineData("planet, moon", "Gilly", 0.0, 0.0, 0.0, 0.0, 0)]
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
            world.StandEmpty();
            return Fly(route, stops);
        }

        // catches: launches timed to where a station was recorded and not to where it is.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void AStationNearHomeThatIsLaterOnItsOrbit_IsMetWhereItIs(string shape, string which, string moon)
        {
            Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            world.DriftStation(PidOf(shape, which), -400.0);
            LoopFlight later = LoopFlight.FromStore(world, "later").Loop();
            Assert.NotNull(later.Unit.MoonLaunch?.Climb);
            NothingJumps(later, Audit(later));
        }

        // catches: a unit kept as it was built although one of the two stations is somewhere else, a route that leaves without
        // it, and launches of a route that change because it was away for a while.
        [Theory]
        [MemberData(nameof(StationsNearHome))]
        public void ARoute_HoldsWhileAStationNearHomeIsAway_AndKeepsItsLaunches(string shape, string which, string moon)
        {
            LoopFlight f = Fly(true, TwoStops(shape, moon, 0.0, 0.0));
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
        [InlineData("moon, planet", First, 0.002, "Minmus")]
        [InlineData("moon, planet", Second, 0.6, "Minmus")]
        [InlineData("planet, moon", First, 0.6, "Gilly")]
        [InlineData("planet, moon", Second, 0.002, "Gilly")]
        public void AStationNearHomePushedInMidRun_TheRunUnderWayIsFinished_ThenTheNextOnesMeetIt(string shape, string which, double share, string moon = "Mun")
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            (double now, int member) = InTheSecondRun(f, share);
            var before = Drawn(f, member, now);
            OrbitSegment orbit = world.StationOrbit(PidOf(shape, which));
            orbit.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(PidOf(shape, which), null, "later", orbit);
            LoopFlight after = Again(f, now);
            Assert.Equal(before, Drawn(after, member, now));
            NothingJumps(after, Audit(after, 3));
        }

        // Such a loop ran on 1.0.6 without a timing to the two stations (owner ruling 2026-12-23: "A run already under way is finished as it
        // was started").
        // catches: the ship on its way at the update put elsewhere, and the next one sent while it still flies.
        [Theory]
        [InlineData("moon, planet", "Minmus", 0.002)]
        [InlineData("moon, planet", "Minmus", 0.4)]
        [InlineData("moon, planet", "Minmus", 0.7)]
        [InlineData("planet, moon", "Minmus", 0.4)]
        [InlineData("planet, moon", "Gilly", 0.4)]
        [InlineData("moon, planet", "Gilly", 0.7)]
        public void ALoopUnderWayAtTheUpdate_FinishesItsRun_ThenTheNextOnesMeetBoth(string shape, string moon, double updatedAt)
        {
            LoopFlight f = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
            double onUT = f.Mission.LoopAnchorUT, span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                f.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = f.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            Assert.NotEqual(true, before.Unit.EarlierRun.Unit.MoonLaunch?.Climb?.IsAimed);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), endUT = leftUT + 0.5 * span;
            while (FirstPassLandingTests.ShipsAt(before, endUT + span / 1000.0).ContainsKey(FirstPassLandingTests.ShipsAt(before, leftUT + 1.0).Keys.Min()))
                endUT += span / 1000.0;
            double updatedUT = leftUT + updatedAt * (endUT - leftUT);
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < endUT; ut += span / 23.0)
                Assert.Equal(FirstPassLandingTests.ShipsAt(before, ut).Values.First(), FirstPassLandingTests.ShipsAt(after, ut).Values.First(), 0);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= endUT, "two ships at once");
            Assert.True(after.Unit.MoonLaunch?.Climb?.IsAimed);
            NothingJumps(after, Audit(after, 4));
        }

        // catches: a third station, or a landing, after the two near home that puts such a flight back to no timing at all.
        [Theory]
        [InlineData("moon, planet", "Minmus", "station")]
        [InlineData("planet, moon", "Minmus", "station")]
        [InlineData("moon, planet", "Minmus", "ground")]
        [InlineData("planet, moon", "Gilly", "ground")]
        [InlineData("moon, planet", "Gilly", "station")]
        public void WithOneMorePlaceAfterwards_TheTwoNearHomeAreStillMet(string shape, string moon, string after)
        {
            Stop[] two = TwoStops(shape, moon, 0.0, 0.0);
            string to = two[2].Body;
            LoopFlight f = Fly(false, two.Append(after == "ground" ? Stop.Ground(to) : Station("E", to, 3.0 * HighAt(to), 0.0, 0.0)).ToArray());
            Assert.True(f.Unit.MoonLaunch?.Climb?.IsAimed);
            NothingJumps(f, Audit(f, 4));
        }

        // As the player loops it, with nothing unticked: the docked stay at the first station is in the loop.
        [Theory]
        [InlineData("station, ground")]
        [InlineData("moon, planet")]
        [InlineData("planet, moon")]
        [InlineData("moon, planet", "Minmus")]
        [InlineData("planet, moon", "Gilly")]
        public void WithTheDockedStayBeforeTheFirstUndockLeftIn_NothingJumps(string shape, string moon = "Mun")
        {
            LoopFlight without = Fly(false, TwoStops(shape, moon, 0.0, 0.0));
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
        [InlineData("moon, planet", 0.0, 0.0, "Minmus")]
        [InlineData("moon, planet", 180.0, 180.0, "Minmus")]
        [InlineData("planet, moon", 0.0, 180.0, "Gilly")]
        [InlineData("planet, moon", 0.0, 0.0, "Gilly")]
        public void InTheGamesLandingMode_AndAgainstTheTurnOfTheMoon_NothingJumps(string shape, double tilt, double tiltOfPlanet, string moon = "Mun")
        {
            Fly(false, TwoStops(shape, moon, tilt, 0.0, tiltOfPlanet));
            LoopFlight game = LoopFlight.FromStore(world, "game");
            game.Mode = ParsekSettings.LandingBodyAlignmentMode;
            game.Loop();
            Assert.NotNull(game.Unit.MoonLaunch?.Climb);
            NothingJumps(game, Audit(game));
        }
    }
}
