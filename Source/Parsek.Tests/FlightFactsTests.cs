using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What one flight, or the flights of one ship, say by the rules of plan R9, section 4: each what counts and what just does not.</summary>
    [Collection("Sequential")]
    public class FlightFactsTests : IDisposable
    {
        public FlightFactsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static double? Value(string rule, List<ShipFacts> ships, string world = null) => FlightFactsCorpus.Ask(rule, world, ships)?.Value;

        private static void Near(double expected, double? actual, double by) => Assert.InRange(actual ?? double.NaN, expected - by, expected + by);

        private static FlightMaker Launched(string id = "a") => new FlightMaker(id).Stand(3);

        // ------------------------------------------------------------------ landings

        [Theory]
        [InlineData(10.5, 10.5, 1)]
        [InlineData(9.5, 10.5, 0)]
        [InlineData(10.5, 9.5, 0)]
        public void ALandingIsTenSecondsDownAfterTenOff(double off, double down, int landings)
        {
            List<ShipFacts> ships = FlightMaker.Ship(Launched().Air(off, 0, 0.1, 80).Roll(down, 0, 0.1, 70));
            Assert.Equal(landings, Value("landings", ships));
        }

        /// <summary>The world it was launched from is none of them.</summary>
        [Theory]
        [InlineData("Mun", 1)]
        [InlineData("Kerbin", 0)]
        public void WorldsLandedOn(string world, int worlds)
        {
            Assert.Equal(worlds, Value("worlds-landed", FlightMaker.Ship(new FlightMaker("a").At(world, 0, 0, 3002).Near(60, 1002).Stand(12))));
        }

        [Fact]
        public void ABounceIsOneLanding_AndATouchAndGoIsNone()
        {
            Assert.Equal(1, Value("landings", FlightMaker.Ship(Launched().Air(60, 0, 0.1, 72).Roll(2, 0, 0.1, 70).Air(4, 0, 0.1, 75).Roll(2, 0, 0.1, 70).Air(3, 0, 0.1, 75).Roll(6, 0, 0.1, 70))));
            Assert.Equal(0, Value("landings", FlightMaker.Ship(Launched().Air(60, 0, 0.1, 72).Roll(4, 0, 0.1, 70).Air(60, 0, 0.2, 500))));
        }

        [Theory]
        [InlineData(TerminalState.Recovered, 1)]
        [InlineData(TerminalState.Landed, 1)]
        [InlineData(TerminalState.Destroyed, 0)]
        public void AShipThatWasLeftOrRecoveredSoonAfterTheTouchLanded(TerminalState end, int landings)
        {
            Assert.Equal(landings, Value("landings", FlightMaker.Ship(Launched().Air(60, 0, 0.1, 72).Roll(2, 0, 0.1, 70).Ends(end))));
        }

        [Fact]
        public void ALandingIsMadeWhole_WhenTheFlightIsCutAtTheTouch()
        {
            var air = Launched("a").Air(60, 0, 0.1, 500).Air(40, 0, 0.1, 72);
            var ground = new FlightMaker("b", air.UT).At("Kerbin", 0, 0.1, 72).Roll(12, 0, 0.1, 70);
            List<ShipFacts> ships = FlightMaker.Ship(air, ground);
            ShipStay landing = Assert.Single(ships[0].Landings);
            Assert.Equal("b", landing.RecordingId);
            Near(428.0 / 40, landing.TouchdownSpeed, 0.01);
            Assert.Equal(1, Value("landings", ships));
        }

        [Fact]
        public void TheTouchdownSpeedIsTheLastSinking()
        {
            ShipStay landing = Assert.Single(FlightMaker.Ship(Launched().Air(60, 0, 0, 500).Air(40, 0, 0, 72).Roll(12, 0, 0, 70))[0].Landings);
            Near(428.0 / 40, landing.TouchdownSpeed, 0.01);
        }

        [Fact]
        public void KerbalsAndDebrisMakeNoLanding()
        {
            foreach (FlightKind kind in new[] { FlightKind.Kerbal, FlightKind.Debris })
                Assert.Equal(0, Value("landings", FlightMaker.Ship(kind, id => double.PositiveInfinity, Launched().Air(60, 0, 0, 72).Roll(12, 0, 0, 70))));
        }

        [Fact]
        public void ASplashdownCountsWhereTheSeaIs()
        {
            List<ShipFacts> ships = FlightMaker.Ship(Launched().Air(60, 0, 1, 0).Float(12).Ends(TerminalState.Splashed));
            Near(1063, Value("splashdown", ships, "Kerbin"), 0.01);
            Assert.Null(Value("splashdown", ships, "Eve"));
            Assert.Equal(1, Value("landings", ships));
            Assert.Null(Value("splashdown", FlightMaker.Ship(Launched().Air(60, 0, 1, 0).Float(8)), "Kerbin"));
            Assert.Null(Value("splashdown", FlightMaker.Ship(Launched().Air(60, 0, 1, 72).Roll(12, 0, 1, 70)), "Kerbin"));
        }

        // ------------------------------------------------------------------ the late word of the recorder

        [Fact]
        public void AStartIsWhereTheShipLeftTheGround_NotWhereTheRecorderSaidSo()
        {
            FlightFacts facts = new FlightMaker("a").Stand(10).SaidDown(3, 150, 70).Air(60, 0, 0, 2000).Facts();
            Assert.Equal(new[] { Footing.Land, Footing.Off }, facts.Stretches.Select(s => s.On));
            Near(1010, facts.Stretches[1].FromUT, 0.6);
        }

        [Fact]
        public void OnAPlainWithoutAir_DownIsWhereItStoppedSinking()
        {
            FlightFacts facts = new FlightMaker("a").At("Minmus", 0, 0, 2000).Near(100, 99).SaidDown(50, FlightMaker.ShipHeight, 0).Roll(5, 0, 0, 0).Stand(30).Facts();
            Assert.Equal(new[] { Footing.Off, Footing.Land }, facts.Stretches.Select(s => s.On));
            Assert.InRange(facts.Stretches[1].FromUT, 1147, 1150.1);
            Near(2, facts.Stretches[1].TouchdownSpeed, 0.1);
        }

        [Fact]
        public void APassLowOverAPlainWithoutAirIsNoLanding()
        {
            FlightFacts facts = new FlightMaker("a").At("Minmus", 0, 0, 2000).Near(100, 99).SaidDown(20, 40, 0).SaidDown(20, 99, 0).Near(100, 2000).Facts();
            Assert.Equal(Footing.Off, Assert.Single(facts.Stretches).On);
        }

        [Fact]
        public void TheSecondOffTheGroundAfterAnUndockingIsNoFlight()
        {
            List<ShipFacts> ships = FlightMaker.Ship(Launched().Air(1, 0, 0, 72).Stand(30));
            Assert.Equal(0, Value("time-in-flight", ships));
            Near(60, Value("time-in-flight", FlightMaker.Ship(Launched().Air(60, 0, 0, 72).Stand(30))), 0.6);
        }

        [Fact]
        public void WhatNobodySawIsNoTimeInFlight()
        {
            var first = new FlightMaker("a").Stand(3).Air(60, 0, 0, 900);
            var second = new FlightMaker("b", first.UT + 1000).At("Kerbin", 0, 0, 900).Air(60, 0, 0, 900);
            Near(120, Value("time-in-flight", FlightMaker.Ship(first, second)), 0.6);
        }

        // catches: months on the way to another planet that count nowhere, because the player warped at the Space Center.
        [Theory]
        [InlineData(TerminalState.Orbiting, 1001350.0)]
        [InlineData(TerminalState.SubOrbital, 1001350.0)]
        [InlineData(TerminalState.Docked, 1350.0)]
        public void ACoastThatNobodyFlewIsTimeInFlight(TerminalState left, double seconds)
        {
            var first = new FlightMaker("a").Stand(3).Air(100, 0, 1, 69000).Space(50, 90000).Orbit(600, 80000, 90000).Ends(left);
            var second = new FlightMaker("b", first.UT + 1e6).At("Kerbin", 0, 0, 90000).Orbit(600, 80000, 90000);
            Near(seconds, Value("time-in-flight", FlightMaker.Ship(first, second)), 5);
        }

        // ------------------------------------------------------------------ heights

        [Fact]
        public void TheHighestAndLowestGroundStoodOn()
        {
            List<ShipFacts> ships = FlightMaker.Ship(new FlightMaker("a").At("Mun", 0, 0, 3002).Stand(5).Roll(100, 0, 1, 3500).Roll(100, 0, 2, 2800).Stand(5));
            Near(3500, Value("peak", ships, "Mun"), 1);
            Near(2800, Value("lowest", ships, "Mun"), 1);
            Assert.Null(Value("peak", ships, "Minmus"));
            Assert.Null(Value("peak", FlightMaker.Ship(new FlightMaker("a").At("Mun", 0, 0, 3002).Near(60, 3002).Roll(8, 0, 0, 3000).Near(60, 4000)), "Mun"));
        }

        [Theory]
        [InlineData(60, 60.0)]
        [InlineData(9, null)]
        public void TheDeepestDive(double depth, double? dive)
        {
            List<ShipFacts> ships = FlightMaker.Ship(new FlightMaker("a").Stand(3).Air(30, 0, 1, 0).Float(5).Float(60, -200, depth));
            Assert.Equal(dive, Value("dive", ships, "Kerbin"));
        }

        [Fact]
        public void TheDeepestInTheAirOfAWorldWithoutGround_CountsWhenTheFlightGoesOn()
        {
            Func<double, List<ShipFacts>> dive = after => FlightMaker.Ship(new FlightMaker("a").At("Jool", 0, 0, 190000).Air(100, 0, 1, 120000).Air(after, 0, 2, 150000));
            Near(120000, Value("deep-in-air", dive(11), "Jool"), 1);
            Assert.InRange(Value("deep-in-air", dive(5), "Jool").Value, 122000, 126000);
            Assert.Null(Value("deep-in-air", dive(11), "Kerbin"));
        }

        // ------------------------------------------------------------------ wheels

        [Fact]
        public void TheWayDrivenIsThatOfAShipOnWheels()
        {
            Func<FlightMaker, List<ShipFacts>> drive = ship => FlightMaker.Ship(ship.Stand(5).Roll(200, 0, 0.2, 70).Stand(5).Roll(100, 0, 0.3, 70).Stand(5));
            double degree = Math.PI / 180 * 600000;
            List<ShipFacts> rover = drive(new FlightMaker("a").Wheels());
            Near(0.3 * degree, Value("distance-driven", rover), 2);
            Near(0.3 * degree, Value("longest-drive", rover), 2);
            Near(0.2 * degree / 200, Value("fastest-on-wheels", rover), 0.1);
            // A lander that slides down a slope, and one without anything to roll on.
            Assert.Equal(0, Value("distance-driven", drive(new FlightMaker("a").Legs())));
            Assert.Null(Value("longest-drive", drive(new FlightMaker("a"))));
            Assert.Equal(0, Value("distance-driven", FlightMaker.Ship(FlightKind.Kerbal, id => double.PositiveInfinity, new FlightMaker("a").Wheels().Stand(5).Roll(200, 0, 0.2, 70))));
        }

        [Fact]
        public void WheelsThatAreUpCarryNothing()
        {
            var ship = new FlightMaker("a").Wheels().Stand(5);
            for (int part = 1; part <= 4; part++)
                ship.Event(PartEventType.GearRetracted, part);
            Assert.Equal(0, Value("distance-driven", FlightMaker.Ship(ship.Roll(200, 0, 0.2, 70))));
        }

        [Fact]
        public void TheRollBeforeAFlightAndAfterItIsNoDrive()
        {
            List<ShipFacts> plane = FlightMaker.Ship(new FlightMaker("a").Wheels().Stand(5).Roll(30, 0, 0.02, 70).Air(60, 0, 0.3, 72).Roll(2, 0, 0.301, 70).Air(3, 0, 0.302, 73).Roll(30, 0, 0.32, 70).Stand(5));
            Assert.Equal(0, Value("distance-driven", plane));
            // To the runway first, and from it to the hangar afterwards.
            List<ShipFacts> taxis = FlightMaker.Ship(new FlightMaker("a").Wheels().Stand(5).Roll(30, 0, 0.01, 70).Stand(5).Roll(30, 0, 0.03, 70).Air(60, 0, 0.3, 72).Roll(30, 0, 0.32, 70).Stand(5).Roll(30, 0, 0.33, 70).Stand(5));
            Near(0.02 * Math.PI / 180 * 600000, Value("distance-driven", taxis), 2);
        }

        [Fact]
        public void AShipThatCrashesAfterItsStartDidNotDrive()
        {
            Assert.Equal(0, Value("distance-driven", FlightMaker.Ship(new FlightMaker("a").Wheels().Stand(5).Roll(30, 0, 0.02, 70).Air(6, 0, 0.03, 90).Ends(TerminalState.Destroyed))));
        }

        [Fact]
        public void AJumpOfARover()
        {
            Func<Action<FlightMaker>, double, List<ShipFacts>> jump = (before, seconds) =>
            {
                FlightMaker rover = new FlightMaker("a").Wheels().Stand(5).Roll(30, 0, 0.02, 70);
                before(rover);
                return FlightMaker.Ship(rover.Air(seconds / 2, 0, 0.025, 90).Air(seconds / 2, 0, 0.03, 72).Roll(30, 0, 0.05, 70));
            };
            Near(0.01 * Math.PI / 180 * 600000, Value("rover-jump", jump(r => { }, 6)), 1);
            Assert.Null(Value("rover-jump", jump(r => { }, 1)));
            Assert.Null(Value("rover-jump", jump(r => r.Event(PartEventType.EngineIgnited), 6)));
            Assert.Null(Value("rover-jump", FlightMaker.Ship(new FlightMaker("a").Stand(5).Roll(30, 0, 0.02, 70).Air(6, 0, 0.03, 72).Roll(30, 0, 0.05, 70))));
        }

        // ------------------------------------------------------------------ kerbals

        private static List<ShipFacts> Kerbal(FlightMaker flight) => FlightMaker.Ship(FlightKind.Kerbal, id => double.PositiveInfinity, flight);

        [Fact]
        public void TheLongestHopOnTheMun()
        {
            double metres = 0.1 * Math.PI / 180 * 200000;
            Near(metres, Value("jetpack-hop", Kerbal(new FlightMaker("a").At("Mun", 0, 0, 3002).Stand(5).Near(30, 3200).At("Mun", 0, 0.1, 3200).Near(30, 3002).Stand(5))), 2);
            Assert.Null(Value("jetpack-hop", Kerbal(new FlightMaker("a").At("Duna", 0, 0, 3002).Stand(5).Air(30, 0, 0.1, 3002).Stand(5))));
            // Out of a ship in the air is no hop.
            Assert.Null(Value("jetpack-hop", Kerbal(new FlightMaker("a").At("Mun", 0, 0, 3200).Near(30, 3002).Stand(5))));
        }

        [Fact]
        public void IntoOrbitByJetpack()
        {
            Func<FlightMaker, FlightMaker> up = kerbal => kerbal.Near(100, 12000).Space(10, 15000).Orbit(600, 12000, 30000);
            Assert.NotNull(Value("jetpack-orbit", Kerbal(up(new FlightMaker("a").At("Minmus", 0, 0, 1002).Stand(5))), "Minmus"));
            Assert.Null(Value("jetpack-orbit", Kerbal(up(new FlightMaker("a").At("Minmus", 0, 0, 3000))), "Minmus"));
            Assert.Null(Value("jetpack-orbit", Kerbal(new FlightMaker("a").At("Minmus", 0, 0, 1002).Stand(5).Near(100, 12000).Orbit(600, -500, 30000)), "Minmus"));
            Assert.Null(Value("jetpack-orbit", FlightMaker.Ship(up(new FlightMaker("a").At("Minmus", 0, 0, 1002).Stand(5))), "Minmus"));
        }

        [Fact]
        public void AParachuteJumpIsAsHighAsHeLeftTheShipAboveTheGround()
        {
            Func<bool, List<ShipFacts>> jump = opens =>
            {
                FlightMaker kerbal = new FlightMaker("a").At("Kerbin", 0, 0, 5000).Air(50, 0, 0, 1000);
                if (opens)
                    kerbal.Event(PartEventType.ParachuteDeployed);
                return Kerbal(kerbal.Air(100, 0, 0, 72).Stand(12));
            };
            Near(4928, Value("parachute-jump", jump(true)), 1);
            Assert.Null(Value("parachute-jump", jump(false)));
            Assert.Null(Value("parachute-jump", Kerbal(new FlightMaker("a").Stand(3).Air(50, 0, 0, 900).Event(PartEventType.ParachuteDeployed).Air(50, 0, 0, 72).Stand(12))));
        }

        [Fact]
        public void KerbalsLanded()
        {
            FlightMaker ship = Launched().Air(60, 0, 0, 72).Stand(12);
            ship.Rec.StartCrew = new Dictionary<string, int> { { "Pilot", 1 }, { "Engineer", 2 } };
            Assert.Equal(3, Value("kerbals-landed", FlightMaker.Ship(ship)));
            Assert.Null(Value("kerbals-landed", FlightMaker.Ship(Launched().Air(60, 0, 0, 72).Stand(12))));
        }

        // ------------------------------------------------------------------ space

        private static FlightMaker Up(string id = "a") => Launched(id).Air(100, 0, 1, 69000).Space(50, 90000);

        [Fact]
        public void TheFirstOrbitIsOneThatClearsTheAirAndStays()
        {
            Near(153, Value("fastest-to-orbit", FlightMaker.Ship(Up().Orbit(600, 80000, 90000))), 0.01);
            Assert.Null(Value("fastest-to-orbit", FlightMaker.Ship(Up().Orbit(600, 69000, 90000))));
            Assert.Null(Value("fastest-to-orbit", FlightMaker.Ship(Up().Orbit(600, 80000, 90000000))));
            Assert.Null(Value("fastest-to-orbit", FlightMaker.Ship(Up().Orbit(600, 80000, 90000, isPredicted: true))));
            // A ship that began in the air was not launched.
            Assert.Null(Value("fastest-to-orbit", FlightMaker.Ship(new FlightMaker("a").At("Kerbin", 0, 0, 90000).Space(5, 90000).Orbit(600, 80000, 90000))));
        }

        [Fact]
        public void AnOrbitFlownWithTheEngineOnIsReadFromThePlaces()
        {
            // Once round in 31 minutes at 80 km, as the ground sees it.
            FlightBody kerbin = FlightFactsBodies.Of("Kerbin").Value;
            double period = 2 * Math.PI * Math.Sqrt(Math.Pow(680000, 3) / kerbin.GravParameter), east = 360 / period - 360 / kerbin.RotationSeconds;
            Func<double, double?> orbit = share => Value("fastest-to-orbit", FlightMaker.Ship(MovingInSpace(east * share)));
            Assert.NotNull(orbit(1));
            Assert.Null(orbit(0.9));
        }

        private static FlightMaker MovingInSpace(double degreesEachSecond)
        {
            FlightMaker ship = Launched().Air(10, 0, 0, 69000).Space(5, 80000);
            TrackSection last = ship.Rec.TrackSections[ship.Rec.TrackSections.Count - 1];
            last.startUT = last.endUT;
            last.endUT += 20;
            last.frames = Enumerable.Range(0, 21).Select(i => new TrajectoryPoint
            {
                ut = last.startUT + i, longitude = degreesEachSecond * i, altitude = 80000, bodyName = "Kerbin", recordedGroundClearance = double.NaN,
            }).ToList();
            ship.Rec.TrackSections.Add(last);
            return ship;
        }

        [Fact]
        public void InOnePieceMeansNothingWasDroppedBeforeTheOrbit()
        {
            Func<Action<FlightMaker>, Action<FlightMaker>, double?> orbit = (before, after) =>
            {
                FlightMaker ship = new FlightMaker("a").Part("launchClamp1").Part("tank").Stand(3);
                ship.Event(PartEventType.Decoupled, 1);
                ship.Air(100, 0, 1, 69000);
                before(ship);
                ship.Space(50, 90000).Orbit(600, 80000, 90000);
                after(ship);
                return Value("one-piece-orbit", FlightMaker.Ship(ship.Space(10, 90000)));
            };
            Near(1153, orbit(s => { }, s => s.Event(PartEventType.Decoupled, 2)), 0.01);
            Assert.Null(orbit(s => s.Event(PartEventType.Decoupled, 2), s => { }));
            Assert.Null(orbit(s => s.Event(PartEventType.Destroyed, 2), s => { }));
            Assert.Null(orbit(s => s.Event(PartEventType.FairingJettisoned, 2), s => { }));
        }

        [Fact]
        public void TheFastestShipIsReadFromItsOrbit()
        {
            // 3200 m/s is what a saved velocity could say.
            FlightMaker ship = Up().Orbit(600, 80000, 200000);
            double mu = FlightFactsBodies.Of("Kerbin").Value.GravParameter;
            Near(Math.Sqrt(mu * (2 / 680000.0 - 1 / 740000.0)), Value("fastest-ship", FlightMaker.Ship(ship)), 0.5);
        }

        [Fact]
        public void TheDistanceFromTheSunAtItsTurningPoints()
        {
            FlightBody sun = FlightFactsBodies.Of("Sun").Value;
            FlightMaker ship = new FlightMaker("a").At("Sun", 0, 0, 1e10).Orbit(1e8, 5e9, 9e9);
            List<ShipFacts> ships = FlightMaker.Ship(ship);
            Near(9e9 + sun.Radius, Value("farthest-from-sun", ships), 1e5);
            Near(5e9 + sun.Radius, Value("closest-to-sun", ships), 1e5);
            // At Kerbin it is as far as Kerbin is, less what it is off Kerbin: 13.6 million km.
            Near(1.36e10, Value("farthest-from-sun", FlightMaker.Ship(Up())), 2e6);
            Assert.True(Value("closest-to-sun", FlightMaker.Ship(Up())) > Value("farthest-from-sun", FlightMaker.Ship(Up())));
        }

        [Fact]
        public void WorldsVisited()
        {
            Assert.Equal(0, Value("worlds-visited", FlightMaker.Ship(Up().Orbit(600, 80000, 90000))));
            Assert.Equal(1, Value("worlds-visited", FlightMaker.Ship(Up().Orbit(600, 80000, 90000).At("Mun", 0, 0, 9000).Orbit(600, 9000, 9000))));
            Assert.Equal(1, Value("worlds-visited", FlightMaker.Ship(new FlightMaker("a").At("Sun", 0, 0, 1e10).Orbit(1e8, 5e9, 9e9))));
            Assert.Equal(0, Value("worlds-visited", FlightMaker.Ship(FlightKind.Debris, id => double.PositiveInfinity, new FlightMaker("a").At("Mun", 0, 0, 9000).Orbit(600, 9000, 9000))));
        }

        [Fact]
        public void HomeFromSpace()
        {
            FlightMaker ship = Up().Air(200, 0, 2, 72).Roll(12, 0, 2, 70);
            List<ShipFacts> ships = FlightMaker.Ship(ship);
            Near(353, Value("longest-mission", ships), 0.1);
            Near(2 * Math.PI / 180 * 600000, Value("closest-to-pad", ships), 2);
            List<ShipFacts> low = FlightMaker.Ship(Launched().Air(200, 0, 2, 72).Roll(12, 0, 2, 70));
            Assert.Null(Value("longest-mission", low));
            Assert.Null(Value("closest-to-pad", low));
        }

        // ------------------------------------------------------------------ air

        [Fact]
        public void AroundByAir()
        {
            Func<double, double, double?> around = (height, end) =>
            {
                FlightMaker plane = Launched().Air(100, 0, 1, height);
                for (int east = 11; east <= 341; east += 10)
                    plane.Air(200, 0, east, height);
                return Value("around-by-air", FlightMaker.Ship(plane.Air((end - 341) * 20, 0, end, height)), "Kerbin");
            };
            // Back within 50 km of where the way began, 4.77 degrees, at 20 s a degree.
            Near((360 - 4.77) * 20, around(10000, 361), 10);
            Assert.Null(around(10000, 348));
            Assert.Null(around(24000, 361));
        }

        [Fact]
        public void AWayToTheSouthPoleAndBackIsNotAroundTheWorld()
        {
            Assert.Null(Value("around-by-air", FlightMaker.Ship(Launched().Air(2000, -89, 0, 9000).Air(2000, 0, 90, 9000).Air(2000, 0, 0, 9000)), "Kerbin"));
        }

        [Fact]
        public void AGlideGoesTwiceAsFarAsItSinks_DownToTheGround()
        {
            double metres = 0.5 * Math.PI / 180 * 600000;
            Func<double, Action<FlightMaker>, double?> glide = (sunk, late) =>
            {
                FlightMaker plane = Launched().Event(PartEventType.EngineIgnited).Air(100, 0, 1, 72 + sunk).Event(PartEventType.EngineShutdown).Air(200, 0, 1.4, 72 + sunk / 5);
                late(plane);
                return Value("longest-glide", FlightMaker.Ship(plane.Air(50, 0, 1.5, 72).Roll(12, 0, 1.51, 70)));
            };
            Near(metres, glide(2000, p => { }), 60);
            Assert.Null(glide(4000, p => { }));
            Assert.Null(glide(2000, p => p.Event(PartEventType.ParachuteDeployed)));
            // A start of the engine makes the rest of the way the glide, if it is one.
            Assert.Null(glide(2000, p => p.Event(PartEventType.EngineIgnited)));
        }

        // ------------------------------------------------------------------ parts

        [Fact]
        public void SolidBoostersThatBurnAtOnce()
        {
            FlightMaker ship = new FlightMaker("a").Part("booster", new[] { "ModuleEngines" }, 375).Part("booster", new[] { "ModuleEngines" }, 375)
                .Part("sepMotor1", new[] { "ModuleEngines" }, 8).Part("booster", new[] { "ModuleEngines" }, 375).Part("engine", new[] { "ModuleEnginesFX" }).Stand(1);
            ship.Event(PartEventType.EngineIgnited, 1).Event(PartEventType.EngineIgnited, 2).Event(PartEventType.EngineIgnited, 3).Event(PartEventType.EngineIgnited, 5).Air(60, 0, 0, 900);
            ship.Event(PartEventType.EngineShutdown, 1).Air(1, 0, 0, 900).Event(PartEventType.EngineIgnited, 4).Air(60, 0, 0, 900);
            Assert.Equal(2, Value("solid-boosters", FlightMaker.Ship(ship)));
        }

        [Fact]
        public void TheBiggestCrashIsWhatIsLostAtOnce()
        {
            FlightMaker ship = new FlightMaker("a").Part("tank").Part("tank", parent: 1).Part("tank", parent: 1).Part("wing").Stand(3);
            ship.Air(20, 0, 0, 900).Event(PartEventType.Destroyed, 4).Air(20, 0, 0, 900).Event(PartEventType.Decoupled, 1).Air(20, 0, 0, 72).Ends(TerminalState.Destroyed);
            List<ShipFacts> ships = FlightMaker.Ship(ship);
            // The pod alone: three tanks left with the one that broke off.
            Assert.Equal(1, Value("biggest-crash", ships));
            Assert.Equal(1, Value("ships-crashed", ships));
            Assert.Equal(1, Value("most-crashed", ships));
            Assert.Equal(5, Value("biggest-crash", FlightMaker.Ship(new FlightMaker("a").Part("tank").Part("tank").Part("tank").Part("tank").Stand(3).Air(20, 0, 0, 72).Ends(TerminalState.Destroyed))));
            Assert.Null(Value("biggest-crash", FlightMaker.Ship(new FlightMaker("a").Stand(3).Air(20, 0, 0, 72).Ends(TerminalState.Destroyed, isPredicted: true))));
        }

        [Fact]
        public void DebrisInAnOrbitThatStays()
        {
            Func<FlightMaker, List<ShipFacts>> piece = flight => FlightMaker.Ship(FlightKind.Debris, id => double.PositiveInfinity, flight);
            Assert.Equal(1, Value("debris-in-orbit", piece(new FlightMaker("a").Orbit(60, 80000, 90000).Ends(TerminalState.Orbiting))));
            Assert.Equal(0, Value("debris-in-orbit", piece(new FlightMaker("a").Orbit(60, 20000, 90000).Ends(TerminalState.SubOrbital))));
            Assert.Equal(0, Value("debris-in-orbit", piece(new FlightMaker("a").Orbit(60, 80000, 90000).Ends(TerminalState.Orbiting, isPredicted: true))));
            Assert.Equal(0, Value("debris-in-orbit", FlightMaker.Ship(new FlightMaker("a").Orbit(60, 80000, 90000).Ends(TerminalState.Orbiting))));
        }

        // ------------------------------------------------------------------ what counts

        [Fact]
        public void NothingCountsFromTheDateOn()
        {
            FlightMaker ship = new FlightMaker("a").At("Mun", 0, 0, 1002).Stand(5).Roll(100, 0, 0.1, 5000).Roll(100, 0, 0.2, 6000).Near(60, 4000).Stand(20);
            Func<double, List<ShipFacts>> until = ut => FlightMaker.Ship(FlightKind.Craft, id => ut, ship);
            Near(6000, Value("peak", until(double.PositiveInfinity), "Mun"), 1);
            double? half = Value("peak", until(1105), "Mun");
            // One step short at most, and never more than was true then.
            Assert.InRange(half.Value, 5000 * 0.97, 5000);
            Assert.Equal(1, Value("landings", until(double.PositiveInfinity)));
            Assert.Equal(0, Value("landings", until(1270)));
            Assert.Null(Value("peak", until(double.NegativeInfinity), "Mun"));
            Assert.Equal(0, Value("time-in-flight", until(1000)));
            Near(30, Value("time-in-flight", until(1235)), 0.6);
        }

        // ------------------------------------------------------------------ the walk

        [Fact]
        public void AWayBesideAnotherShipIsReadFromItsTruePlaces_OrIsAGap()
        {
            FlightMaker ship = Launched().Air(60, 0, 1, 5000);
            TrackSection beside = ship.Rec.TrackSections[1];
            beside.referenceFrame = ReferenceFrame.Relative;
            beside.bodyFixedFrames = beside.frames;
            // Metres beside the other ship, which read as degrees would be far away.
            beside.frames = beside.frames.ConvertAll(p => new TrajectoryPoint { ut = p.ut, latitude = 5000, longitude = -9000, altitude = 12, bodyName = "Kerbin", recordedGroundClearance = double.NaN });
            ship.Rec.TrackSections[1] = beside;
            double whole = Value("fastest-ship", FlightMaker.Ship(Launched().Air(60, 0, 1, 5000))).Value;
            Near(whole, Value("fastest-ship", FlightMaker.Ship(ship)), 0.001);
            beside.bodyFixedFrames = null;
            ship.Rec.TrackSections[1] = beside;
            Assert.Null(Value("fastest-ship", FlightMaker.Ship(ship)));
        }

        [Fact]
        public void AJumpOfThePlacesIsNoSpeed()
        {
            FlightMaker ship = Launched().Air(60, 0, 0.1, 5000);
            double before = Value("fastest-ship", FlightMaker.Ship(ship)).Value;
            ship.At("Kerbin", 0, 0.2, 5000).Air(60, 0, 0.3, 5000);
            TrackSection jumped = ship.Rec.TrackSections[2];
            jumped.boundaryDiscontinuityMeters = 1047;
            ship.Rec.TrackSections[2] = jumped;
            Near(before, Value("fastest-ship", FlightMaker.Ship(ship)), 2);
        }

        [Fact]
        public void WhatParsekPredictedIsLeftOut()
        {
            FlightMaker ship = Launched().Air(60, 0, 0.1, 5000).Air(60, 0, 0.1, 72).Roll(20, 0, 0.1, 70);
            for (int i = 2; i < 4; i++)
            {
                TrackSection section = ship.Rec.TrackSections[i];
                section.source = TrackSectionSource.Predicted;
                ship.Rec.TrackSections[i] = section;
            }
            Assert.Equal(0, Value("landings", FlightMaker.Ship(ship)));
        }

        /// <summary>A loop or a route flies a recording again and makes none (PlaybackRows), so all it can change is the recording's own switch.</summary>
        [Fact]
        public void ALoopChangesNothing()
        {
            FlightMaker ship = Launched().Air(60, 0, 0, 72).Stand(20);
            string key = FlightFactsMemory.KeyOf(ship.Rec);
            ship.Rec.LoopPlayback = true;
            Assert.Equal(key, FlightFactsMemory.KeyOf(ship.Rec));
            Assert.Equal(1, Value("landings", FlightMaker.Ship(ship)));
        }

        // ------------------------------------------------------------------ steps

        [Fact]
        public void TheBestUpToADate_IsNeverTooGood()
        {
            var most = new StatSteps();
            var least = new StatSteps(least: true, grain: 5);
            for (int i = 1; i <= 1000; i++)
            {
                most.Add(i, i);
                least.Add(i, 1000 - i);
            }
            Assert.Equal(1000, most.Before(double.PositiveInfinity).Value.Value);
            Assert.Equal(0, least.Before(double.PositiveInfinity).Value.Value);
            for (int ut = 2; ut <= 1000; ut++)
            {
                Assert.InRange(most.Before(ut).Value.Value, (ut - 1) * 0.97 - 1, ut - 1);
                Assert.InRange(least.Before(ut).Value.Value, 1000 - (ut - 1), (1000 - (ut - 1)) * 1.03 + 6);
            }
            Assert.Null(most.Before(1));
            Assert.True(most.Count < 300);
        }
    }
}
