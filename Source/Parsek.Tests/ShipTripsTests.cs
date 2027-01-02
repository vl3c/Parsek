using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>What needs several flights (plan R9, section 4a): trips over docks and stages, the way round a world, ships at the same time.</summary>
    [Collection("Sequential")]
    public class ShipTripsTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly FlightLinks links = new FlightLinks();
        private readonly Dictionary<string, FlightMaker> flights = new Dictionary<string, FlightMaker>();
        private Func<string, double> countsUntil = id => double.PositiveInfinity;

        public ShipTripsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        // ------------------------------------------------------------------ flights by hand

        private FlightMaker Add(FlightMaker flight, string ship, string launch, FlightKind kind = FlightKind.Craft, string from = null)
        {
            string id = flight.Rec.RecordingId;
            flights[id] = flight;
            links.Flights.Add(new FlightLink { RecordingId = id, CraftKey = ship, CraftKind = kind, IsLaunch = id == launch, LaunchId = launch });
            if (from != null)
                links.Passages.Add(new FlightPassage { UT = flight.Rec.StartUT, FromKey = from, RecordingId = id });
            return flight;
        }

        /// <summary>From the pad into space.</summary>
        private FlightMaker Launch(string id, double ut, string ship = null) => Add(new FlightMaker(id, ut).Stand(3).Air(97, 0, 0, 69000).Space(100, 90000), ship ?? id, id);

        /// <summary>100 s in space by default.</summary>
        private FlightMaker Coast(string id, double ut, string ship, string launch, string from = null, string world = "Kerbin", double seconds = 100)
        {
            return Add(new FlightMaker(id, ut).At(world, 0, 0, 90000).Space(seconds, 90000), ship, launch, from: from);
        }

        /// <summary>Down to a world at 60 s, and up again after a while: 100 s by default.</summary>
        private FlightMaker Lands(string id, double ut, string ship, string launch, string world, int kerbals = 0, double down = 20, string from = null)
        {
            var flight = new FlightMaker(id, ut).At(world, 0, 0, 90000);
            flight.Rec.StartCrew = new Dictionary<string, int> { { "Pilot", kerbals } };
            flight = world == "Laythe" ? flight.Air(60, 0, 0, 1002).Roll(down, 0, 0, 1000).Air(20, 0, 0, 90000) : flight.Near(60, 1002).Roll(down, 0, 0, 1000).Near(20, 90000);
            return Add(flight, ship, launch, from: from);
        }

        /// <summary>Out of space and down on Kerbin at 60 s.</summary>
        private FlightMaker Home(string id, double ut, string ship, string launch, int kerbals = 0, double down = 20, string from = null)
        {
            var flight = new FlightMaker(id, ut).At("Kerbin", 0, 0, 90000).Space(10, 80000).Air(50, 0, 0, 72).Roll(down, 0, 0, 70);
            flight.Rec.StartCrew = new Dictionary<string, int> { { "Pilot", kerbals } };
            return Add(flight, ship, launch, from: from);
        }

        /// <param name="merged">The flight that goes on from it.</param>
        private void Dock(double ut, string merged, string ship, string other) => links.Docks.Add(new FlightDock { UT = ut, RecordingId = merged, CraftKey = ship, OtherKey = other });

        private List<ShipFacts> Ships()
        {
            Dictionary<string, FlightFacts> facts = flights.ToDictionary(f => f.Key, f => f.Value.Facts());
            return ShipJoin.Make(links, id => facts.ContainsKey(id) ? facts[id] : null, countsUntil);
        }

        private StatValue? Answer(string entry, string name = null) => FlightFactsCorpus.Ask(entry, name, Ships(), flights.Values.Select(f => f.Rec));

        private double? Value(string entry, string name = null)
        {
            double? value = Answer(entry, name)?.Value;
            // No order of anything matters.
            links.Flights.Reverse();
            links.Docks.Reverse();
            links.Passages.Reverse();
            Assert.Equal(value, Answer(entry, name)?.Value);
            return value;
        }

        // ------------------------------------------------------------------ trips

        [Theory]
        [InlineData(11, 11, 1060.0)]
        [InlineData(8, 11, null)]
        [InlineData(11, 8, null)]
        public void MunAndBack(double onTheMun, double atHome, double? seconds)
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Mun", down: onTheMun);
            Home("c", 2000, "a", "a", down: atHome);
            Assert.Equal(seconds, Value("mun-and-back"));
            if (seconds != null)
                Assert.Equal("c", Answer("mun-and-back").Value.RecordingId);
            Assert.Null(Value("mun-and-minmus"));
            Assert.Equal(onTheMun > 10 ? 560 : (double?)null, Value("fastest-landing", "Mun"));
            Assert.Null(Value("fastest-landing", "Minmus"));
        }

        /// <summary>Every launch on the way is paid for; only a ship that went alone lifted all by itself.</summary>
        [Theory]
        [InlineData(false, true, 20000.0, 30.0)]
        [InlineData(true, true, 65000.0, null)]
        [InlineData(true, false, null, null)]
        public void TheCheapestAndTheLightestTrip(bool docks, bool isTankerNoted, double? cost, double? weight)
        {
            Launch("a", 1000, "ship");
            flights["a"].Rec.FlightNotes = new List<FlightNote> { FlightNote.Of(FlightNoteKind.LaunchWeight, 1000, 30, "Kerbin"), FlightNote.Of(FlightNoteKind.LaunchValue, 1000, 20000, "Kerbin") };
            if (docks)
            {
                Launch("t", 200, "tanker");
                if (isTankerNoted)
                    flights["t"].Rec.FlightNotes = new List<FlightNote> { FlightNote.Of(FlightNoteKind.LaunchValue, 200, 45000, "Kerbin") };
                Coast("m", 1300, "ship", "a");
                Dock(1300, "m", "ship", "tanker");
            }
            Lands("b", 1500, "ship", "a", "Mun");
            Assert.Null(Value("cheapest-mun-trip"));
            Assert.Null(Value("lightest-trip"));
            Home("c", 2000, "ship", "a");
            Assert.Equal(cost, Value("cheapest-mun-trip"));
            Assert.Equal(weight, Value("lightest-trip"));
        }

        /// <summary>From where nobody knows when it was launched, from another world, or with no launch at all, no time is counted.</summary>
        [Fact]
        public void ATripBeginsWithALaunchOnKerbin()
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            links.Flights.RemoveAll(f => f.RecordingId == "a");
            Assert.Null(Value("mun-and-back"));
            Assert.Null(Value("fastest-landing", "Mun"));

            links.Flights.Clear();
            Add(new FlightMaker("a", 1000).At("Minmus", 0, 0, 1002).Stand(5).Near(100, 90000), "a", "a");
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            Assert.Null(Value("mun-and-back"));
        }

        /// <summary>The lander leaves the capsule, lands, comes back and is let go; the capsule goes home.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALanderThatComesBackToItsShip_IsOnTheTrip(bool comesBack)
        {
            Launch("a", 1000, "capsule");
            Coast("b", 1500, "capsule", "a", world: "Mun", seconds: 600);
            Lands("l", 1500, "lander", "a", "Mun", from: "capsule");
            if (comesBack)
            {
                Coast("m", 2100, "capsule", "a", world: "Mun");
                Dock(2100, "m", "capsule", "lander");
                Coast("dropped", 2200, "lander", "a", from: "capsule", world: "Mun");
            }
            Home("c", 2300, "capsule", "a");
            Assert.Equal(comesBack ? 1360 : (double?)null, Value("mun-and-back"));
            // One launch went to the Mun either way.
            Assert.Equal(1, Value("worlds-one-trip"));
        }

        /// <summary>It is counted from the first launch of them all, and not at all where one of them came from nowhere.</summary>
        [Fact]
        public void AShipThatDocks_BringsItsLaunch()
        {
            Launch("t", 200, "tanker");
            Launch("a", 1000, "ship");
            Coast("m", 1300, "ship", "a");
            Dock(1300, "m", "ship", "tanker");
            Lands("b", 1500, "ship", "a", "Mun");
            Home("c", 2000, "ship", "a");
            Assert.Equal(1860, Value("mun-and-back"));
            Assert.Equal(1360, Value("fastest-landing", "Mun"));
            TripLanding home = ShipTrips.Of(Ships(), "Kerbin").Single(t => t.LaunchId == "a").Landings.Last();
            Assert.Equal(new[] { "a", "t" }, home.Launches);
            Assert.Equal("b", Assert.Single(home.Before).RecordingId);

            links.Docks[0] = new FlightDock { UT = 1300, RecordingId = "m", CraftKey = "ship", OtherKey = null };
            Assert.Null(Value("mun-and-back"));
            Assert.Null(Value("fastest-landing", "Mun"));
            Assert.Equal(1, Value("worlds-one-trip"));
        }

        /// <summary>What another ship did before it met this one is no part of its trip, and a ship that stayed at the Mun brought nobody home.</summary>
        [Fact]
        public void WhatAStationsVisitorsDidBefore_IsNotTheTripOfTheNextOne()
        {
            Launch("s", 100, "station");
            Launch("x", 1000, "miner");
            Lands("x2", 1500, "miner", "x", "Mun");
            Coast("s2", 2000, "station", "s");
            Dock(2000, "s2", "station", "miner");
            Launch("c", 3000, "capsule");
            Coast("s3", 3300, "station", "s");
            Dock(3300, "s3", "station", "capsule");
            Home("c2", 3500, "capsule", "c", from: "station");
            Assert.Null(Value("mun-and-back"));
            Assert.Equal(1, Value("worlds-one-trip"));
            Assert.Equal(560, Value("fastest-landing", "Mun"));
        }

        /// <summary>A gateway: while the capsule is docked to it, its lander goes down and comes back.</summary>
        [Fact]
        public void ALanderOfTheStation_IsOnTheTripOfTheShipThatWaitsThere()
        {
            Launch("s", 500, "station");
            Launch("c", 1000, "capsule");
            Coast("s2", 1300, "station", "s", world: "Mun");
            Dock(1300, "s2", "station", "capsule");
            Lands("l", 1400, "lander", "s", "Mun", from: "station");
            Coast("s3", 1600, "station", "s", world: "Mun");
            Dock(1600, "s3", "station", "lander");
            Home("c2", 1700, "capsule", "c", from: "station");
            Assert.Equal(1260, Value("mun-and-back"));
        }

        /// <summary>Ships that came and went do not make one trip of a station's whole life.</summary>
        [Fact]
        public void AStationIsNoTrip()
        {
            Launch("s", 100, "station");
            double ut = 1000;
            foreach (string world in new[] { "Mun", "Minmus", "Duna" })
            {
                Launch("go" + world, ut, world);
                Coast("s" + world, ut + 300, "station", "s");
                Dock(ut + 300, "s" + world, "station", world);
                Lands("at" + world, ut + 400, world, "go" + world, world, from: "station");
                Coast("back" + world, ut + 600, "station", "s");
                Dock(ut + 600, "back" + world, "station", world);
                ut += 1000;
            }
            Assert.Equal(1, Value("worlds-one-trip"));
        }

        [Theory]
        [InlineData(1, 1, 1, 1560.0)]
        [InlineData(1, 0, 1, null)]
        [InlineData(1, 1, 0, null)]
        public void MunAndMinmus_WithAKerbalAboardEachTime(int onTheMun, int onMinmus, int atHome, double? seconds)
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Minmus", kerbals: onMinmus);
            Lands("c", 2000, "a", "a", "Mun", kerbals: onTheMun);
            Home("d", 2500, "a", "a", kerbals: atHome);
            Assert.Equal(seconds, Value("mun-and-minmus"));
            Assert.Equal(1560, Value("mun-and-back"));
            Assert.Equal(2, Value("worlds-one-trip"));
        }

        /// <summary>A mother ship, a lander of its launch and one of another launch share the five moons.</summary>
        [Theory]
        [InlineData(5)]
        [InlineData(4)]
        public void JoolFive(int moons)
        {
            Launch("l", 400, "second");
            Launch("a", 1000, "mother");
            Coast("m", 1300, "mother", "a");
            Dock(1300, "m", "mother", "second");
            double ut = 2000;
            foreach (string moon in new[] { "Laythe", "Tylo", "Vall", "Bop", "Pol" }.Take(moons))
            {
                bool isSecond = moon == "Bop" || moon == "Pol";
                string lander = isSecond ? "second" : "first";
                Lands("at" + moon, ut, lander, isSecond ? "l" : "a", moon, kerbals: 1, from: "mother");
                Coast("from" + moon, ut + 200, "mother", "a", world: "Jool");
                Dock(ut + 200, "from" + moon, "mother", lander);
                ut += 500;
            }
            Home("c", 9000, "mother", "a", kerbals: 3);
            Assert.Equal(moons == 5 ? 8660 : (double?)null, Value("jool-5"));
            Assert.Equal(moons, Value("worlds-one-trip"));
        }

        /// <summary>One that did not come back left its world out.</summary>
        [Fact]
        public void TheProbesOfOneLaunch_AreOnOneTrip()
        {
            Launch("a", 1000, "carrier");
            Lands("p1", 1500, "one", "a", "Ike", from: "carrier");
            Lands("p2", 1500, "two", "a", "Duna", from: "carrier");
            Lands("p3", 1700, "one", "a", "Ike");
            StatValue answer = Answer("worlds-one-trip").Value;
            Assert.Equal(2, answer.Value);
            Assert.Equal(1560, answer.UT);
        }

        /// <summary>What was home and starts again from there begins no trip and goes on with none.</summary>
        [Fact]
        public void ATripIsOverAtHome()
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            Add(new FlightMaker("d", 3000).Stand(3).Air(97, 0, 0, 69000).Space(100, 90000), "a", "a");
            Lands("e", 3500, "a", "a", "Minmus");
            Assert.Equal(1, Value("worlds-one-trip"));
            Assert.Null(Value("fastest-landing", "Minmus"));
            // A hop on Kerbin with no space in it ends none.
            flights["c"] = new FlightMaker("c", 2000).At("Kerbin", 0, 0, 9000).Air(60, 0, 0, 72).Roll(20, 0, 0, 70);
            Assert.Equal(2, Value("worlds-one-trip"));
        }

        /// <summary>Who walks from a parked rover to the rocket brings no launch; who changes into a lander that waits there does.</summary>
        [Fact]
        public void AKerbalWhoChangesShips()
        {
            Add(new FlightMaker("r", 100).Stand(50), "rover", "r");
            Add(new FlightMaker("k1", 150).Stand(20), "kerbal 1", "r", FlightKind.Kerbal, from: "rover");
            Add(new FlightMaker("a", 1000).Stand(3), "ship", "a");
            Add(new FlightMaker("a2", 1003).Stand(3).Air(97, 0, 0, 69000).Space(100, 90000), "ship", "a", from: "kerbal 1");
            Launch("w", 700, "waits");
            Coast("a3", 1400, "ship", "a", world: "Mun");
            Add(new FlightMaker("k2", 1400).At("Mun", 0, 0, 90000).Space(20, 90000), "kerbal 2", "a", FlightKind.Kerbal, from: "ship");
            Lands("w2", 1420, "waits", "w", "Mun", from: "kerbal 2");
            Add(new FlightMaker("k3", 1520).At("Mun", 0, 0, 90000).Space(20, 90000), "kerbal 3", "w", FlightKind.Kerbal, from: "waits");
            Home("c", 1600, "ship", "a", from: "kerbal 3");
            Assert.Equal(960, Value("mun-and-back"));

            links.Flights.RemoveAll(f => f.CraftKey == "waits" || f.CraftKey == "kerbal 3" || f.CraftKey == "kerbal 2");
            links.Passages.RemoveAll(p => p.RecordingId == "c" || p.RecordingId == "k2");
            Lands("b", 1500, "ship", "a", "Mun");
            Assert.Equal(660, Value("mun-and-back"));
        }

        [Fact]
        public void AFlightThatCouldNotBeRead_LeavesTheBeginningOpen()
        {
            Launch("a", 1000);
            links.Flights.Add(new FlightLink { RecordingId = "unread", CraftKey = "a", LaunchId = "a" });
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            Assert.Null(Value("mun-and-back"));
            Assert.Equal(1, Value("worlds-one-trip"));
        }

        [Fact]
        public void ATripCountsUpToTheDateOfEachFlight()
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            countsUntil = id => id == "c" ? 2050 : double.PositiveInfinity;
            Assert.Null(Value("mun-and-back"));
            Assert.Equal(560, Value("fastest-landing", "Mun"));
            countsUntil = id => id == "b" ? 1550 : double.PositiveInfinity;
            Assert.Null(Value("fastest-landing", "Mun"));
            Assert.Null(Value("mun-and-back"));
            countsUntil = id => id == "a" ? 1000 : double.PositiveInfinity;
            Assert.Null(Value("mun-and-back"));
            Assert.Null(Value("worlds-one-trip"));
        }

        [Fact]
        public void AnomaliesOfOneTrip()
        {
            Launch("a", 1000);
            Lands("b", 1500, "a", "a", "Mun");
            Home("c", 2000, "a", "a");
            Launch("d", 3000);
            Func<string, double, string, StandingMilestone> find = (id, ut, flight) => new StandingMilestone { MilestoneId = id, UT = ut, RecordingId = flight };
            var facts = new OwnFacts
            {
                Ships = Ships(), StartWorld = "Kerbin", Milestones = new[]
                {
                    find("POIMunUFO", 1570, "b"), find("POIMunRandolith", 1590, "b"),
                    find("POIKerbinUFO", 2070, "c"), // home by then
                    find("POIMunUFO", 3100, "d"), find("POIKerbinPyramids", 3100, "d"), find("Mun/Landing", 1560, "b"),
                },
            };
            StatValue answer = StatTable.Of("anomalies-one-trip").Answer(facts, null).Value;
            Assert.Equal(2, answer.Value);
            Assert.Equal(1590, answer.UT);
            Assert.Equal("b", answer.RecordingId);
            facts.CountsUntil = id => id == "b" ? 1580 : double.PositiveInfinity;
            Assert.Equal(1, StatTable.Of("anomalies-one-trip").Answer(facts, null).Value.Value);
        }

        // ------------------------------------------------------------------ around by land or water

        private static FlightMaker Drive(FlightMaker rover, double from, double to, double ground = 70)
        {
            for (double east = from; east < to; east += 10)
                rover.Roll(200, 0, Math.Min(east + 10, to), ground);
            return rover;
        }

        private double? AroundByLand(params FlightMaker[] parts) => FlightFactsCorpus.Ask("around-by-land", parts[0].Rec.Points[0].bodyName, FlightMaker.Ship(parts))?.Value;

        private static void Near(double expected, double? actual, double by) => Assert.InRange(actual ?? double.NaN, expected - by, expected + by);

        [Fact]
        public void AroundByLandOrWater_OverSeveralFlights()
        {
            FlightMaker first = Drive(new FlightMaker("a").Stand(3), 0, 100), second = new FlightMaker("b", first.UT + 500).At("Kerbin", 0, 100, 72);
            Drive(second, 100, 200).Float(60);
            Assert.Null(AroundByLand(first, second));
            FlightMaker third = Drive(new FlightMaker("c", second.UT).At("Kerbin", 0, 200, 72), 200, 361);
            Near((360 - 4.77) * 20 + 560, AroundByLand(first, second, third), 30);
            // Just too far from where it began.
            Assert.Null(AroundByLand(first, second, Drive(new FlightMaker("c", second.UT).At("Kerbin", 0, 200, 72), 200, 354)));
            // Carried by another ship meanwhile.
            Assert.Null(AroundByLand(first, second, Drive(new FlightMaker("c", second.UT).At("Kerbin", 0, 200.2, 72), 200.2, 361)));
            Assert.NotNull(AroundByLand(first, second, Drive(new FlightMaker("c", second.UT).At("Kerbin", 0, 200.05, 72), 200.05, 361)));
        }

        [Theory]
        [InlineData(29, true)]
        [InlineData(31, false)]
        public void AHopIsNoFlight(double seconds, bool counts)
        {
            FlightMaker rover = Drive(new FlightMaker("a").Stand(3), 0, 200).Air(seconds, 0, 200.5, 72);
            Assert.Equal(counts, AroundByLand(Drive(rover, 200.5, 361)) != null);
        }

        /// <summary>50 km is most of the way round Minmus, so there it is 10 degrees.</summary>
        [Theory]
        [InlineData(351, true)]
        [InlineData(349, false)]
        public void OnASmallWorldTheEndIsNearerToTheStart(double end, bool counts)
        {
            Assert.Equal(counts, AroundByLand(Drive(new FlightMaker("a").At("Minmus", 0, 0, 1002), 0, end, 1000)) != null);
        }

        [Fact]
        public void AKerbalOnFoot_AndAShipAfterATool_WentAroundNothing()
        {
            FlightMaker way = Drive(new FlightMaker("a").Stand(3), 0, 361);
            Assert.NotNull(AroundByLand(way));
            Assert.Null(FlightFactsCorpus.Ask("around-by-land", "Kerbin", FlightMaker.Ship(FlightKind.Kerbal, id => double.PositiveInfinity, way)));
            Assert.Null(FlightFactsCorpus.Ask("around-by-land", "Kerbin", FlightMaker.Ship(FlightKind.Craft, id => way.UT - 600, way)));
        }

        /// <summary>The finder asks few places: a way round that never closes took 50 ms and more when it asked them all.</summary>
        [Fact]
        public void AWayThatNeverClosesIsCheap()
        {
            var clock = new Stopwatch();
            foreach (double end in new[] { 361.0, 350.0 })
            {
                var all = new WayAround(50000.0 / 600000 * 180 / Math.PI);
                for (int i = 0; i * 0.25 <= end; i++)
                    all.Add(new FlightPlace { UT = i, Longitude = i * 0.25001 }, "a");
                clock.Restart();
                StatValue? best = all.Close();
                output.WriteLine("one way to " + end + ": ms=" + clock.Elapsed.TotalMilliseconds.ToString("F2"));
                Assert.Equal(end > 360, best != null);
            }
            // Around the start at 60 km for hours after the way round.
            var circling = new WayAround(50000.0 / 600000 * 180 / Math.PI);
            for (int i = 0; i * 0.25 <= 350; i++)
                circling.Add(new FlightPlace { UT = i, Longitude = i * 0.25001 }, "a");
            for (int i = 0; i < 10000; i++)
                circling.Add(new FlightPlace { UT = 2000 + i, Latitude = 5.9 * Math.Sin(i * 0.05), Longitude = 5.9 * Math.Cos(i * 0.05) }, "a");
            clock.Restart();
            circling.Close();
            output.WriteLine("circling: ms=" + clock.Elapsed.TotalMilliseconds.ToString("F2"));
            Assert.True(clock.Elapsed.TotalMilliseconds < 500, clock.Elapsed.TotalMilliseconds + " ms");
        }

        /// <summary>The finder answers what asking every place answers.</summary>
        [Fact]
        public void TheFinderMissesNoWay()
        {
            var random = new Random(5);
            int found = 0;
            for (int round = 0; round < 60; round++)
            {
                var way = new WayAround(8);
                var places = new List<FlightPlace>();
                double north = 0, east = 0;
                for (int i = 0; i < 500; i++)
                {
                    var place = new FlightPlace { UT = i, Latitude = north, Longitude = east };
                    places.Add(place);
                    way.Add(place, "a");
                    north = Math.Max(-20, Math.Min(20, north + random.NextDouble() * 2 - 1));
                    east += 0.3 + random.NextDouble() * (round % 3);
                }
                double? least = null;
                for (int start = 0; start < places.Count; start += 4)
                {
                    int at = places.FindIndex(start, p => FlightPlace.DegreesBetween(places[start], p) >= 170);
                    at = at < 0 ? at : places.FindIndex(at, p => FlightPlace.DegreesBetween(places[start], p) <= 8);
                    if (at >= 0)
                        least = Math.Min(least ?? double.MaxValue, at - start);
                }
                found += least != null ? 1 : 0;
                Assert.Equal(least, way.Close()?.Value);
            }
            Assert.InRange(found, 10, 59);
        }

        // ------------------------------------------------------------------ at the same time

        [Theory]
        [InlineData(1050, 2.0)]
        [InlineData(1098, 2.0)]
        [InlineData(1101, null)] // the first one is in space by then
        public void LaunchesAtOnce(double second, double? ships)
        {
            Launch("a", 1000);
            Launch("b", second - 3);
            // It never comes to space.
            Add(new FlightMaker("c", second - 3).Stand(3).Air(97, 0, 0, 60000), "c", "c");
            // A stage that flies on by itself is no launch.
            Coast("d", 1050, "stage", "a", from: "a");
            Assert.Equal(ships, Value("launches-at-once"));
            countsUntil = id => id == "b" ? second + 50 : double.PositiveInfinity;
            Assert.Null(Value("launches-at-once"));
        }

        /// <param name="north">Metres beside the first one.</param>
        private FlightMaker Plane(string id, double north, double ut = 1000, double seconds = 60, string launch = null, double height = 5000)
        {
            double off = north / 600000 * 180 / Math.PI;
            return Add(new FlightMaker(id, ut).At("Kerbin", off, 0, height).Air(seconds, off, seconds / 60, height), id, launch ?? id);
        }

        [Theory]
        [InlineData(190, 60, 2.0)]
        [InlineData(210, 60, null)]
        [InlineData(190, 10, 2.0)]
        [InlineData(190, 9, null)]
        public void TwoShipsSideBySide(double metres, double seconds, double? ships)
        {
            Plane("a", 0);
            Plane("b", metres, seconds: seconds);
            Assert.Equal(ships, Value("formation"));
            if (ships != null)
                Assert.Equal(1010, Answer("formation").Value.UT);
        }

        /// <summary>All within 200 m of one of them, that is, and not of each other.</summary>
        [Fact]
        public void TheBiggestFormation()
        {
            Plane("a", 0);
            Plane("b", 190);
            Plane("c", -190);
            Assert.Equal(3, Value("formation"));
            Assert.Equal("a", Answer("formation").Value.RecordingId);
            Plane("d", 380);
            Assert.Equal(3, Value("formation"));
            // A piece of the first one's own launch, one that stands on the ground, and one above the lowest third of the air.
            Plane("e", 10, launch: "a");
            Add(new FlightMaker("f").At("Kerbin", 0, 0, 72).Stand(60), "f", "f");
            Plane("g", 20, height: 24000);
            Assert.Equal(3, Value("formation"));
            countsUntil = id => id == "b" ? 1009 : double.PositiveInfinity;
            Assert.Equal(2, Value("formation"));
        }

        [Fact]
        public void AFormationGoesOnOverACut()
        {
            Plane("a", 0, seconds: 12);
            FlightMaker first = Plane("b", 100, seconds: 6);
            var second = new FlightMaker("b2", first.UT).At("Kerbin", 100.0 / 600000 * 180 / Math.PI, 0.1, 5000).Air(6, 100.0 / 600000 * 180 / Math.PI, 0.2, 5000);
            Add(second, "b", "b");
            Assert.Equal(2, Value("formation"));
        }

        /// <summary>Two flights are looked at once; then only what changed is.</summary>
        [Fact]
        public void APairIsReadOnceUntilOneOfThemChanges()
        {
            var log = new List<string>();
            Plane("a", 0);
            Plane("b", 100);
            Plane("far", 50000);
            List<ShipFacts> ships = Ships();
            List<Recording> recordings = flights.Values.Select(f => f.Rec).ToList();
            var memory = new FlightMeetings();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            foreach (string expected in new[] { "looked=1 read=2 meetings=1", "looked=0 read=0 meetings=1" })
            {
                log.Clear();
                ParsekLog.ResetRateLimitsForTesting();
                FlightMeeting met = Assert.Single(FlightFactsCorpus.MeetingsOf(memory, ships, recordings));
                Assert.Equal("a b 1000 1060", met.RecordingId + " " + met.OtherId + " " + met.FromUT + " " + met.UntilUT);
                Assert.Contains(log, l => l.Contains("[RaceStats]") && l.Contains("flights in pairs: near=1 " + expected));
            }
            flights["b"].Rec.PrecHash = "other";
            log.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            Assert.Single(FlightFactsCorpus.MeetingsOf(memory, ships, recordings));
            Assert.Contains(log, l => l.Contains("looked=1 read=2"));
            Assert.Equal(1, memory.Count);
            // Not on disk as it is now.
            flights["b"].Rec.FilesDirty = true;
            Assert.Empty(FlightFactsCorpus.MeetingsOf(memory, ships, recordings));
        }

        // ------------------------------------------------------------------ the table

        /// <summary>KSP's own moons are in no game whose planet list has others.</summary>
        [Theory]
        [InlineData("Mun Minmus", "mun-and-back mun-and-minmus cheapest-mun-trip")]
        [InlineData("Mun Laythe Vall Tylo Bop", "mun-and-back cheapest-mun-trip")]
        [InlineData("Iota Ceti", "")]
        public void AnEntryThatNamesWorlds_IsThereWhereTheyAre(string worlds, string ids)
        {
            List<StatWorld> there = worlds.Split(' ').Select(name => new StatWorld { Name = name }).ToList();
            Assert.Equal(ids, string.Join(" ", StatTable.Entries.Where(e => e.NeedsWorlds != null && e.IsIn(there)).Select(e => e.Id)));
            OwnStats asked = OwnStats.Ask(new OwnFacts(), there, GameCalendar.StockKerbin);
            Assert.Equal(ids.Contains("mun-and-back"), asked.NotAsked.Contains("mun-and-back"));
            Assert.DoesNotContain("jool-5", asked.NotAsked);
        }
    }
}
