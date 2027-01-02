using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The entries that the running game's notes answer (multiplayer R9-03): one that counts, one just under the limit, one that does not score.</summary>
    [Collection("Sequential")]
    public class FlightNoteRulesTests : IDisposable
    {
        public FlightNoteRulesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = _ => { };
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static string Told(StatValue? value) => value == null ? null : FormattableString.Invariant($"{value.Value.Value:0.###} @{value.Value.UT:0.#} {value.Value.RecordingId}");

        private static string Ask(string entry, IReadOnlyList<ShipFacts> ships) => Told(FlightFactsCorpus.Ask(entry, null, ships));

        /// <summary>The same flights, of which the named one counts up to a date.</summary>
        private static string AskUntil(string entry, double until, params FlightMaker[] flights) => Ask(entry, FlightMaker.Ship(FlightKind.Craft, id => until, flights));

        /// <summary>From the pad into an orbit that it is weighed in at 1303 s.</summary>
        private static FlightMaker ToOrbit(string id = "up", double weight = 25, double value = 40000, int parts = 30)
        {
            return new FlightMaker(id).Note(FlightNoteKind.LaunchWeight, 100).Note(FlightNoteKind.LaunchValue, 60000).Stand(3).Air(100, 0, 0, 69000).Space(200, 90000)
                .Weighed(weight, value, parts).Orbit(1000, 90000, 95000);
        }

        [Fact]
        public void AtItsLaunch()
        {
            FlightFacts facts = ToOrbit().Facts();
            Assert.Equal(100, facts.WeightAtLaunch);
            Assert.Equal(60000, facts.ValueAtLaunch);
            Assert.True(double.IsNaN(new FlightMaker("b").Stand(3).Facts().WeightAtLaunch));
        }

        [Theory]
        [InlineData("heaviest-in-orbit", "25 @1303 up", "60 @2303 up")]
        [InlineData("dearest-in-orbit", "40000 @1303 up", "90000 @2303 up")]
        [InlineData("most-parts-in-orbit", "30 @1303 up", "75 @2303 up")]
        public void InOrbit(string entry, string first, string docked)
        {
            FlightMaker flight = ToOrbit();
            Assert.Equal(first, AskUntil(entry, double.PositiveInfinity, flight));
            // Put together there it is one ship, and nothing counts from the date of a tool on.
            flight.Weighed(60, 90000, 75).Orbit(100, 90000, 95000);
            Assert.Equal(docked, AskUntil(entry, double.PositiveInfinity, flight));
            Assert.Equal(first, AskUntil(entry, 2303, flight));
            Assert.Null(AskUntil(entry, 1303, flight));
            Assert.Null(Ask(entry, FlightMaker.Ship(FlightKind.Debris, id => double.PositiveInfinity, flight)));
            Assert.Null(Ask(entry, FlightMaker.Ship(new FlightMaker("old").Stand(3).Air(100, 0, 0, 69000).Space(200, 90000).Orbit(100, 90000, 95000))));
        }

        [Fact]
        public void ToOrbitInOnePiece()
        {
            const string entry = "heaviest-to-orbit";
            // Only as it came there, not what was put together later.
            FlightMaker flight = ToOrbit().Weighed(60, 90000, 75);
            Assert.Equal("25 @1303 up", AskUntil(entry, double.PositiveInfinity, flight));
            Assert.Null(AskUntil(entry, 1303, flight));

            var staged = new FlightMaker("s").Stand(3).Air(100, 0, 0, 69000).Event(PartEventType.Decoupled).Space(200, 90000).Weighed(25, 1, 1).Orbit(100, 90000, 95000);
            Assert.Null(AskUntil(entry, double.PositiveInfinity, staged));
            var later = new FlightMaker("l").Stand(3).Air(100, 0, 0, 69000).Space(200, 90000).Weighed(25, 1, 1).Space(5, 90000).Event(PartEventType.Decoupled).Orbit(100, 90000, 95000);
            Assert.Equal("25 @1303 l", AskUntil(entry, double.PositiveInfinity, later));
            // Round the Mun it has burned what it had over Kerbin; a ship that began in the air was not launched.
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("m").Stand(3).Air(100, 0, 0, 69000).Space(5, 90000).At("Mun", 0, 0, 20000).Space(5, 20000).Weighed(9, 1, 1)));
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("a").At("Kerbin", 0, 0, 60000).Space(200, 90000).Weighed(25, 1, 1).Orbit(100, 90000, 95000)));
        }

        private readonly FlightLinks links = new FlightLinks();
        private readonly Dictionary<string, FlightFacts> facts = new Dictionary<string, FlightFacts>();

        private void Add(FlightMaker flight, string ship, string launch, bool isLaunch = false)
        {
            facts[flight.Rec.RecordingId] = flight.Facts();
            links.Flights.Add(new FlightLink { RecordingId = flight.Rec.RecordingId, CraftKey = ship, CraftKind = FlightKind.Craft, IsLaunch = isLaunch, LaunchId = launch });
        }

        private List<ShipFacts> Ships() => ShipJoin.Make(links, id => facts[id], id => double.PositiveInfinity);

        /// <summary>An undocking is saved as no dropped part, so the other ship of the launch tells it.</summary>
        [Theory]
        [InlineData(1200, false)]
        [InlineData(1400, true)]
        public void APieceThatUndockedOnTheWay(double undockedUT, bool isWhole)
        {
            Add(ToOrbit(), "ship", "up", isLaunch: true);
            Add(new FlightMaker("piece", undockedUT).At("Kerbin", 0, 0, 80000).Space(20, 90000), "piece", "up");
            Assert.Equal(isWhole ? "25 @1303 up" : null, Ask("heaviest-to-orbit", Ships()));
            Assert.Equal(isWhole, Ask("one-piece-orbit", Ships()) != null);
        }

        [Fact]
        public void ADockOnTheWay_IsNotOnePiece()
        {
            Add(ToOrbit(), "ship", "up", isLaunch: true);
            Add(new FlightMaker("other", 900).At("Kerbin", 0, 0, 80000).Space(20, 90000), "other", "other");
            links.Docks.Add(new FlightDock { UT = 1250, RecordingId = "up", CraftKey = "ship", OtherKey = "other" });
            Assert.Null(Ask("heaviest-to-orbit", Ships()));
        }

        private static FlightMaker Landed(double height = 80000, double holds = 20)
        {
            return new FlightMaker("x").Stand(3).Air(100, 0, 0, 69000).Space(200, height).Air(300, 0, 1, 72).Note(FlightNoteKind.Touchdown, 11.5).Stand(10.5)
                .Note(FlightNoteKind.LandedWeight, 12).Stand(holds);
        }

        [Fact]
        public void LandedInOnePiece()
        {
            const string entry = "heaviest-landed";
            Assert.Equal("12 @1613.5 x", AskUntil(entry, double.PositiveInfinity, Landed()));
            Assert.Null(AskUntil(entry, 1613, Landed()));
            // Never in space; without the parts it lost on the way; on the pad it stood on.
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("low").Stand(3).Air(300, 0, 1, 20000).Air(300, 0, 1, 72).Stand(11).Note(FlightNoteKind.LandedWeight, 12).Stand(5)));
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("s").Stand(3).Air(100, 0, 0, 69000).Event(PartEventType.Decoupled).Space(200, 80000).Air(300, 0, 1, 72).Stand(11)
                .Note(FlightNoteKind.LandedWeight, 12).Stand(5)));
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("p").Stand(11).Note(FlightNoteKind.LandedWeight, 12).Stand(5)));
        }

        [Fact]
        public void TheHardestLanding()
        {
            const string entry = "hardest-landing";
            Assert.Equal("11.5 @1603 x", AskUntil(entry, double.PositiveInfinity, Landed()));
            Assert.Null(AskUntil(entry, 1603, Landed()));
            // A leg broke off, or it did not stay down.
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("b").Stand(3).Air(100, 0, 1, 5000).Air(100, 0, 1, 72).Note(FlightNoteKind.Touchdown, 30).Stand(1)
                .Event(PartEventType.Destroyed).Stand(30)));
            Assert.Null(AskUntil(entry, double.PositiveInfinity, new FlightMaker("h").Stand(3).Air(100, 0, 1, 5000).Air(100, 0, 1, 72).Note(FlightNoteKind.Touchdown, 30).Stand(8).Ends(TerminalState.Destroyed)));
            // The piece that is lost long after it came down has nothing to do with it.
            Assert.Equal("30 @1203 c", AskUntil(entry, double.PositiveInfinity, new FlightMaker("c").Stand(3).Air(100, 0, 1, 5000).Air(100, 0, 1, 72).Note(FlightNoteKind.Touchdown, 30).Stand(15)
                .Event(PartEventType.Destroyed).Stand(30)));
        }

        [Fact]
        public void ThrustCountsOnlyOfAShipThatReachedSpace()
        {
            FlightMaker Flight(double top) => new FlightMaker("t").Stand(3).Note(FlightNoteKind.Thrust, 800).Air(100, 0, 0, top).Note(FlightNoteKind.Thrust, 900).Space(20, top);
            Assert.Equal("900 @1103 t", AskUntil("most-thrust", double.PositiveInfinity, Flight(75000)));
            Assert.Null(AskUntil("most-thrust", 1103, Flight(75000)));
            Assert.Null(AskUntil("most-thrust", double.PositiveInfinity, new FlightMaker("t").Stand(3).Note(FlightNoteKind.Thrust, 800).Air(100, 0, 0, 60000)));
        }

        public static IEnumerable<object[]> Readings() => new[]
        {
            new object[] { "most-antennas", FlightNoteKind.Antennas, 4.0, 6.0, "6", "4" }, new object[] { "farthest-signal", FlightNoteKind.Signal, 7e5, 9e7, "90000000", "700000" },
            new object[] { "hottest", FlightNoteKind.Hottest, 300.0, 1200.0, "1200", "300" }, new object[] { "coldest", FlightNoteKind.Coldest, 300.0, 40.0, "40", "300" },
            new object[] { "highest-pressure", FlightNoteKind.Pressure, 50.0, 101.3, "101.3", "50" }, new object[] { "strongest-gravity", FlightNoteKind.Gravity, 1.6, 9.8, "9.8", "1.6" },
            new object[] { "most-science-sent", FlightNoteKind.Transmission, 5.0, 24.5, "24.5", "5" }, new object[] { "hardest-g-force", FlightNoteKind.GForce, 3.0, 8.0, "8", "3" },
        };

        /// <summary>The best of the whole flight, the best before a tool, and none of a stage nobody flew or of a flight without the instrument.</summary>
        [Theory]
        [MemberData(nameof(Readings))]
        public void AReading(string entry, object kind, double first, double best, string told, string toldBefore)
        {
            var of = (FlightNoteKind)kind;
            FlightMaker flight = new FlightMaker("r").Stand(10).Note(of, first).Air(90, 0, 0, 30000).Note(of, best).Air(60, 0, 0, 20000);
            Assert.Equal(told + " @1100 r", AskUntil(entry, double.PositiveInfinity, flight));
            Assert.Equal(toldBefore + " @1010 r", AskUntil(entry, 1100, flight));
            Assert.Null(AskUntil(entry, 1010, flight));
            Assert.Null(Ask(entry, FlightMaker.Ship(FlightKind.Debris, id => double.PositiveInfinity, flight)));
            Assert.Null(Ask(entry, FlightMaker.Ship(new FlightMaker("old").Stand(10))));
        }

        /// <summary>The last seconds of a ship that is destroyed are its crash.</summary>
        [Theory]
        [InlineData(9.5, "3 @1010 g")]
        [InlineData(10.5, "12 @1100 g")]
        public void AGForceMustBeSurvived(double flewOn, string told)
        {
            FlightMaker flight = new FlightMaker("g").Stand(10).Note(FlightNoteKind.GForce, 3).Air(90, 0, 0, 3000).Note(FlightNoteKind.GForce, 12).Air(flewOn, 0, 0, 72).Ends(TerminalState.Destroyed);
            Assert.Equal(told, AskUntil("hardest-g-force", double.PositiveInfinity, flight));
        }

        [Fact]
        public void TheOreOfAnotherMap_IsNone()
        {
            List<ShipFacts> ships = FlightMaker.Ship(new FlightMaker("o").Stand(10).Note(FlightNoteKind.Ore, 0.1234).Stand(10));
            StatEntry entry = StatTable.Of("richest-ore");
            Assert.Equal("12.34 @1010 o", Told(entry.Answer(new OwnFacts { Ships = ships, HasSharedOre = true }, null)));
            Assert.Null(entry.Answer(new OwnFacts { Ships = ships }, null));
            Assert.Null(entry.Answer(new OwnFacts { Ships = FlightMaker.Ship(FlightKind.Craft, id => 1010, new FlightMaker("o").Stand(10).Note(FlightNoteKind.Ore, 0.1234)), HasSharedOre = true }, null));
        }

        /// <summary>A tanker of 100 t gives 4000 units of 5 kg to a station.</summary>
        private void Supply(FlightMaker up = null, string where = null, string resource = "LiquidFuel", bool sameLaunch = false, double? earlierDock = null)
        {
            FlightMaker docked = where == null ? new FlightMaker("t2", 1303).At("Kerbin", 0, 0, 90000).Space(100, 90000) : new FlightMaker("t2", 1303).At(where, 0, 0, 72).Stand(100);
            Func<double, Dictionary<string, ResourceAmount>> amounts = units => new Dictionary<string, ResourceAmount> { { resource, new ResourceAmount { amount = units, maxAmount = 9000 } } };
            docked.Rec.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "w", DockUT = 1303, UndockUT = 1400, DockTransportResources = amounts(5000), UndockTransportResources = amounts(1000),
                    DockEndpointResources = amounts(0), UndockEndpointResources = amounts(4000),
                },
            };
            Add(up ?? new FlightMaker("t1").Note(FlightNoteKind.LaunchWeight, 100).Stand(3).Air(100, 0, 0, 69000).Space(200, 90000), "tanker", "t1", isLaunch: true);
            Add(docked, "tanker", "t1");
            Add(new FlightMaker("s1", 500).At("Kerbin", 0, 0, 90000).Space(900, 90000), "station", "s1");
            links.Docks.Add(new FlightDock { UT = 1303, RecordingId = "t2", CraftKey = "tanker", OtherKey = "station", IsSameLaunch = sameLaunch });
            if (earlierDock != null)
                links.Docks.Add(new FlightDock { UT = earlierDock.Value, RecordingId = "t1", CraftKey = "tanker", OtherKey = "station" });
            links.Givers.Add(new FlightGiver { WindowId = "w", CraftKey = "tanker", TakerKey = "station", IsSameLaunch = sameLaunch });
        }

        private string Tanker() => Ask("leanest-tanker", Ships());

        [Fact]
        public void TheLeanestTanker()
        {
            Supply();
            Assert.Equal("20 @1400 t2", Tanker());
        }

        [Fact]
        public void NoLeanestTanker_ThatTookFuelOnTheWay()
        {
            Supply(earlierDock: 1200);
            Assert.Null(Tanker());
        }

        [Fact]
        public void NoLeanestTanker_ThatDrilled()
        {
            Supply(new FlightMaker("t1").Note(FlightNoteKind.LaunchWeight, 100).Stand(3).Note(FlightNoteKind.Ore, 0.05).Air(100, 0, 0, 69000).Space(200, 90000));
            Assert.Null(Tanker());
        }

        [Fact]
        public void NoLeanestTanker_OnTheGroundOfItsLaunch_ButOnAnother()
        {
            Supply(new FlightMaker("t1").Note(FlightNoteKind.LaunchWeight, 100).Stand(303), "Kerbin");
            Assert.Null(Tanker());
            links.Flights.Clear();
            links.Docks.Clear();
            links.Givers.Clear();
            Supply(where: "Mun");
            Assert.Equal("20 @1400 t2", Tanker());
        }

        [Theory]
        [InlineData("UnknownGoo", false)]
        [InlineData("LiquidFuel", true)]
        public void NoLeanestTanker_OfAnUnknownWeight_OrToItsOwnStage(string resource, bool sameLaunch)
        {
            Supply(resource: resource, sameLaunch: sameLaunch);
            Assert.Null(Tanker());
        }

        [Fact]
        public void NoLeanestTanker_WithoutItsWeightAtTheLaunch()
        {
            Supply(new FlightMaker("t1").Stand(3).Air(100, 0, 0, 69000).Space(200, 90000));
            Assert.Null(Tanker());
        }

        /// <summary>The facts of a flight are read again when a note of it changes.</summary>
        [Fact]
        public void TheKeyOfAFlight_HasItsNotes()
        {
            FlightMaker flight = new FlightMaker("k").Stand(3);
            string bare = FlightFactsMemory.KeyOf(flight.Rec), one = FlightFactsMemory.KeyOf(flight.Note(FlightNoteKind.Thrust, 5).Rec), two = FlightFactsMemory.KeyOf(flight.Note(FlightNoteKind.Thrust, 6).Rec);
            Assert.Equal(3, new[] { bare, one, two }.Distinct().Count());
        }

        // ------------------------------------------------------------------ the ore

        [Fact]
        public void ANewGame_GetsTheOreOfItsId()
        {
            const string race = "race_0123456789abcdef0123456789abcdef";
            var scenario = new ConfigNode("SCENARIO");
            RaceOreMap.Write(scenario, race);
            ConfigNode settings = scenario.GetNode("RESOURCE_SETTINGS");
            Assert.Equal("562095879", settings.GetValue("GameSeed"));
            Assert.Equal("562095879", settings.GetValue("ROCMissionSeed"));
            Assert.Equal("21600", settings.GetValue("MaxDeltaTime"));
            // Over what stock has written there.
            settings.SetValue("GameSeed", "5");
            settings.SetValue("MaxDeltaTime", "100");
            RaceOreMap.Write(scenario, race);
            Assert.Single(scenario.GetNodes("RESOURCE_SETTINGS"));
            Assert.Equal("562095879", settings.GetValue("GameSeed"));
            Assert.Equal("100", settings.GetValue("MaxDeltaTime"));
        }

        [Fact]
        public void TheOreIsShared_WhenTheSaveHasTheGamesSeed()
        {
            const string race = "race_0123456789abcdef0123456789abcdef";
            int? seed = null;
            Func<bool> asked = RaceOreMap.Asked(race, () => seed);
            Assert.False(asked());
            seed = 562095879;
            Assert.True(asked());
            seed = null;
            Assert.True(asked());
            seed = 77;
            Assert.False(asked());
            seed = null;
            Assert.False(asked());
        }
    }
}
