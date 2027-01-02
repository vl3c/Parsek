using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What hangs between flights: docks, what was handed over, kerbals who left, pieces of one launch, and the date a flight counts up to.</summary>
    [Collection("Sequential")]
    public class ShipJoinTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public ShipJoinTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private readonly FlightLinks links = new FlightLinks();
        private readonly Dictionary<string, FlightFacts> facts = new Dictionary<string, FlightFacts>();

        private void Add(FlightMaker flight, string ship, string launch = null, FlightKind kind = FlightKind.Craft, bool isLaunch = false)
        {
            facts[flight.Rec.RecordingId] = flight.Facts();
            links.Flights.Add(new FlightLink { RecordingId = flight.Rec.RecordingId, CraftKey = ship, CraftKind = kind, IsLaunch = isLaunch, LaunchId = launch });
        }

        private double? Value(string rule, Func<string, double> until = null) => FlightFactsCorpus.Ask(rule, null, Ships(until))?.Value;

        private List<ShipFacts> Ships(Func<string, double> until = null)
        {
            return ShipJoin.Make(links, id => facts.ContainsKey(id) ? facts[id] : null, until ?? (id => double.PositiveInfinity));
        }

        /// <summary>A tanker of its own launch docks with a station and gives it fuel.</summary>
        private void Supply(double units, bool sameLaunch = false, double? undocked = 1400, string taker = "station")
        {
            var tanker = new FlightMaker("t1").Stand(3).Air(100, 0, 0, 69000).Space(197, 90000);
            var docked = new FlightMaker("t2", 1300).At("Kerbin", 0, 0, 90000).Space(100, 90000);
            docked.Rec.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "w", DockUT = 1300, UndockUT = undocked ?? double.NaN,
                    DockTransportResources = Amounts(500), UndockTransportResources = Amounts(500 - units),
                    DockEndpointResources = Amounts(20), UndockEndpointResources = Amounts(20 + units),
                },
            };
            Add(tanker, "tanker", "t1", isLaunch: true);
            Add(docked, "tanker", "t1");
            Add(new FlightMaker("s1", 500).At("Kerbin", 0, 0, 90000).Space(800, 90000), "station", "s1");
            links.Docks.Add(new FlightDock { UT = 1300, RecordingId = "t2", CraftKey = "tanker", OtherKey = "station", IsSameLaunch = sameLaunch });
            links.Givers.Add(new FlightGiver { WindowId = "w", CraftKey = "tanker", TakerKey = taker, IsSameLaunch = sameLaunch });
        }

        private static Dictionary<string, ResourceAmount> Amounts(double units) => new Dictionary<string, ResourceAmount>
        {
            { "LiquidFuel", new ResourceAmount { amount = units, maxAmount = 1000 } }, { "ElectricCharge", new ResourceAmount { amount = units, maxAmount = 1000 } },
        };

        [Fact]
        public void ASupplyFlightHasGivenSomethingWhenItUndocks()
        {
            Supply(200);
            Assert.Equal(1400, Value("supply-flight"));
            Assert.Equal(1, Value("supply-flights"));
            Assert.Equal(200, Value("supply-LiquidFuel"));
            Assert.Null(Value("supply-Ore"));
            Assert.Equal(1, Value("most-stops"));
            Assert.Equal(300, Value("fastest-docking"));
            Assert.Equal(new[] { "LiquidFuel" }, facts["t2"].Handovers.Single().Given.Keys);
        }

        [Fact]
        public void NothingIsGivenByAShipThatStaysDocked_OrGivesLessThanAUnit_OrTakes()
        {
            foreach (Action supply in new Action[] { () => Supply(200, undocked: null), () => Supply(0.5), () => Supply(-20) })
            {
                links.Flights.Clear();
                links.Docks.Clear();
                links.Givers.Clear();
                supply();
                Assert.Null(Value("supply-flight"));
                Assert.Equal(0, Value("supply-flights"));
            }
        }

        [Fact]
        public void BackToTheShipItCameFromIsNoSupply_AndNoFastDocking_ButADock()
        {
            Supply(200, sameLaunch: true);
            Assert.Null(Value("supply-flight"));
            Assert.Null(Value("fastest-docking"));
            Assert.Equal(1, Value("dockings"));
        }

        [Fact]
        public void ASupplyWhoseTakerIsNotKnownDoesNotCount()
        {
            Supply(200, taker: null);
            Assert.Null(Value("supply-flight"));
        }

        [Fact]
        public void AWindowOnTwoFlightsIsGivenOnce()
        {
            Supply(200);
            var cut = new FlightMaker("t3", 1400).At("Kerbin", 0, 0, 90000).Space(50, 90000);
            Add(cut, "tanker", "t1");
            facts["t3"].Handovers.AddRange(facts["t2"].Handovers);
            Assert.Single(Ships().SelectMany(s => s.Handovers));
        }

        [Fact]
        public void ADockIsCountedOnce_AndTheTimeAfterItForOneShip()
        {
            Supply(200);
            Assert.Equal(1, Value("dockings"));
            // 300 s less the time on the ground, 100 s docked, and the station's 800 s.
            Assert.InRange(Value("time-in-flight").Value, 1196, 1198);
            Assert.All(Ships(), s => Assert.Single(s.Docks));
        }

        [Fact]
        public void KerbalsWhoLeft()
        {
            Supply(200);
            Add(new FlightMaker("k", 600).At("Kerbin", 0, 0, 90000).Space(20, 90000), "kerbal k", kind: FlightKind.Kerbal);
            links.Exits.Add(new FlightExit { UT = 600, RecordingId = "k", CraftKey = "station" });
            Assert.Equal(1, Value("kerbals-outside"));
            Assert.Equal(0, Value("kerbals-outside", id => id == "k" ? 600 : double.PositiveInfinity));
        }

        [Fact]
        public void StagesOfOneLaunchThatCameHome()
        {
            Func<string, FlightMaker> down = id => new FlightMaker(id, 1100).At("Kerbin", 0, 0, 9000).Air(100, 0, 0, 72).Roll(12, 0, 0, 70);
            Add(new FlightMaker("a").Stand(3).Air(97, 0, 0, 9000), "ship", "a", isLaunch: true);
            Add(down("b"), "ship", "a");
            Add(down("c"), "stage", "a", FlightKind.Debris);
            Add(down("d"), "other", "x");
            Add(new FlightMaker("e", 1100).At("Kerbin", 0, 0, 9000).Air(100, 0, 0, 72).Ends(TerminalState.Destroyed), "lost", "a", FlightKind.Debris);
            Assert.Equal(2, Value("stages-home"));
        }

        [Fact]
        public void ACrashTakesWhatBrokeOffAtThatMomentWithIt_AndNotAStageThatFellBefore()
        {
            Func<string, double, int, FlightMaker> falls = (id, seconds, parts) =>
            {
                var piece = new FlightMaker(id).At("Kerbin", 0, 0, 900);
                for (int i = 1; i < parts; i++)
                    piece.Part("tank");
                return piece.Air(seconds, 0, 0, 72).Ends(TerminalState.Destroyed);
            };
            Add(falls("ship", 100, 4), "ship", "ship");
            Add(falls("wing", 101.5, 3), "wing", "ship", FlightKind.Debris);
            Add(falls("stage", 60, 20), "stage", "ship", FlightKind.Debris);
            Assert.Equal(7, Value("biggest-crash"));
        }

        [Fact]
        public void TheFleetIsWhatStandsNow()
        {
            Add(new FlightMaker("o").At("Kerbin", 0, 0, 90000).Space(20, 90000).Ends(TerminalState.Orbiting), "o");
            Add(new FlightMaker("l").Stand(20).Ends(TerminalState.Landed), "l");
            Add(new FlightMaker("gone").Stand(20).Ends(TerminalState.Landed), "gone");
            Add(new FlightMaker("d").Stand(20).Ends(TerminalState.Landed), "d", kind: FlightKind.Debris);
            var own = new OwnFacts
            {
                Ships = Ships(),
                Leftovers = new[] { "o", "l", "d" }.Select(id => new StandingLeftover { RecordingId = id }).Concat(new[] { new StandingLeftover { RecordingId = "gone", UntilUT = 2000 } }).ToList(),
            };
            Assert.Equal(1, FlightRules.All.Single(r => r.id == "fleet-space").rule(own, null).Value.Value);
            Assert.Equal(1, FlightRules.All.Single(r => r.id == "fleet-ground").rule(own, null).Value.Value);
        }

        [Fact]
        public void AFlightThatCouldNotBeReadIsAGap_AndNothingIsInOnePieceOverIt()
        {
            Add(new FlightMaker("a").Stand(3).Air(100, 0, 0, 69000), "ship", "a", isLaunch: true);
            links.Flights.Add(new FlightLink { RecordingId = "unread", CraftKey = "ship", LaunchId = "a" });
            Add(new FlightMaker("c", 1200).At("Kerbin", 0, 0, 90000).Orbit(600, 80000, 90000), "ship", "a");
            Assert.Null(Value("one-piece-orbit"));
            Assert.Equal(200, Value("fastest-to-orbit"));
            Assert.Contains(log, l => l.Contains("[RaceStats]") && l.Contains("flights joined: flights=3 unread=1 ships=1"));
        }

        [Fact]
        public void AVisitToAPlaceIsWithinItsDistanceWhileItStood()
        {
            Add(new FlightMaker("a").Stand(5).Roll(200, 0, 0.2, 70), "ship");
            ShipFacts ship = Ships().Single();
            double degree = Math.PI / 180 * 600000;
            StatValue? near = ship.StoodNear("Kerbin", 90 / degree, 0.1, 100, 0, double.PositiveInfinity);
            Assert.InRange(near.Value.UT, 1095, 1115);
            Assert.Null(ship.StoodNear("Kerbin", 110 / degree, 0.1, 100, 0, double.PositiveInfinity));
            Assert.Null(ship.StoodNear("Kerbin", 0, 0.1, 100, 1150, double.PositiveInfinity));
            Assert.Null(ship.StoodNear("Kerbin", 0, 0.1, 100, 0, 1050));
            Assert.Null(ship.StoodNear("Mun", 0, 0.1, 100, 0, double.PositiveInfinity));
        }

        // ------------------------------------------------------------------ the date a flight counts up to

        [Fact]
        public void ScoresUntil_AgreesWithTheBoard()
        {
            var random = new Random(7);
            string[] kinds = { FlightTools.TestTooling, "Cheat" };
            for (int round = 0; round < 200; round++)
            {
                var recordings = Enumerable.Range(0, 4).Select(i => new StandingRecording { Id = "r" + i, TreeId = "m" + i / 2, StartUT = 0, EndUT = 100 }).ToList();
                foreach (StandingRecording rec in recordings)
                {
                    if (random.Next(3) == 0)
                        rec.Tools.Add(new StandingMark { MarkKind = kinds[random.Next(2)], UT = random.Next(100) });
                    if (random.Next(3) == 0)
                        rec.Uncounted.Add(new StandingMark { MarkKind = "set", UT = random.Next(100) });
                }
                var marks = new List<StandingMark>();
                if (random.Next(3) == 0)
                    marks.Add(new StandingMark { MarkKind = "funds", UT = random.Next(100) });
                bool testGame = random.Next(2) == 0;
                var until = new ScoresUntil(recordings, marks, testGame);
                var tools = new FlightTools(recordings);
                foreach (StandingRecording rec in recordings)
                {
                    for (int ut = 0; ut <= 100; ut++)
                    {
                        // As RaceBoard.CheckClaims judges a claim.
                        StandingMark? tool = tools.UsedBy(new StandingMilestone { RecordingId = rec.Id, UT = ut });
                        bool scores = (tool == null || testGame && tool.Value.MarkKind == FlightTools.TestTooling)
                            && !(RaceBoard.First(rec.Uncounted)?.UT <= ut) && !(RaceBoard.First(marks)?.UT <= ut);
                        Assert.Equal(scores, ut < until.Of(rec.Id));
                    }
                }
            }
            Assert.Equal(double.NegativeInfinity, new ScoresUntil(new StandingRecording[0], new StandingMark[0], false).Of("not shared"));
        }
    }
}
