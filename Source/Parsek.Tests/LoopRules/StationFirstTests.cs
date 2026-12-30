using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that dock with a station of their own planet before they go to a moon or another planet, and come home (rules
    /// file sections 6 and 14).</summary>
    [Collection("Sequential")]
    public class StationFirstTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationFirstTests()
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

        private LoopFlight Play(params Stop[] stops)
        {
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = log.Add;
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "station-first";
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: two docks with a flight to the Mun between them read as one stop, so nothing holds the ship to the station at the
        // second (it docked 1,600 km beside it), and laps round Kerbin between two docks read as such a flight.
        [Fact]
        public void ADockBackAfterAnotherBody_IsAStopOfItsOwn_AndOneRoundTheSameBodyIsNot()
        {
            LoopFlight byTheMun = Play(Pad, K, Stop.Ground("Mun"), Stop.Again("K")), round = Play(Pad, K, Stop.Orbit("Kerbin", 400e3, 2), Stop.Again("K"));
            MissionTrip trip = byTheMun.Trip();
            Assert.Equal(new[] { 1, 1 }, trip.Stops.Select(s => s.Docks));
            Assert.Equal(1, trip.BackAtDestinationIndex);
            Assert.Equal(-1, trip.NextStationIndex);
            Assert.Equal(2, Assert.Single(round.Trip().Stops).Docks);
            Assert.Equal(-1, round.Trip().BackAtDestinationIndex);
            // One round the Mun turns with it: the way back by an orbit round Kerbin parts nothing.
            MissionTrip atTheMun = Play(Pad, Stop.Station("M", "Mun", 60e3), Stop.Orbit("Kerbin", 300e3, 2), Stop.Again("M")).Trip();
            Assert.Equal(2, Assert.Single(atTheMun.Stops).Docks);
            // The launches of 1.0.6 are worked out again from what it read.
            Assert.Equal(2, Assert.Single(MissionTripReader.Read(byTheMun.Tree, byTheMun.Windows(), byTheMun.Committed).Stops).Docks);
        }

        // catches: a flight begun in an orbit taken as one that starts at its first station, which leaves the dock back there between
        // start and destination untimed: every dock was 460 to 1,870 km off.
        [Fact]
        public void BegunInAnOrbit_BackAtTheStationAndOnToAnother_KeepsAllThreeDocksAsStops()
        {
            MissionTrip on = Play(Stop.Orbit("Kerbin", 100e3, 2), K, Stop.Ground("Mun"), Stop.Again("K"), Stop.Station("L", "Kerbin", 350e3)).Trip();
            Assert.Same(on, on.FromFirstStation());
            MissionTrip back = Play(Stop.Orbit("Kerbin", 100e3, 2), K, Stop.Ground("Mun"), Stop.Again("K")).Trip();
            Assert.True(back.FromFirstStation().ReturnFocus.IsSet);
        }

        // catches: a station on a tilted orbit that gets no launch at all: it is met exactly, but seldom.
        [Fact]
        public void BackAtATiltedStation_EveryLaunchIsExact()
        {
            LoopFlight l = Play(Pad, Stop.Station("K", "Kerbin", 200e3, 5.0), Stop.Ground("Mun"), Stop.Again("K"));
            AuditResult audit = RuleAudit.Run(l, 2);
            Assert.NotEmpty(audit.Launches);
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
        }

        // catches: the ship of a loop that ran at the update thrown onto the new timing in the middle of its flight.
        [Theory]
        [InlineData("kerbin-station-mun-ground-same-station")]
        [InlineData("kerbin-station-duna-ground-and-back")]
        [InlineData("low-orbit-kerbin-station-mun-ground-same-station-and-another")]
        public void TheShipUnderWay_FinishesAsItStarted(string name)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            AssertFinishesAsItStarted(ForgedFlights.Play(world, name, false), 0.4);
        }

        // catches: the same launches as before the update, but other laps at the moon and on the way home, which the dock back
        // needs: the ship under way jumped 20 minutes ahead.
        [Theory]
        [InlineData(false, 0.4)]
        [InlineData(false, 0.7)]
        [InlineData(true, 0.7)]
        public void TheShipUnderWayFromAnOrbitAndDownHome_FinishesAsItStarted(bool roundTheMun, double updatedAt)
            => AssertFinishesAsItStarted(
                Play(Stop.Orbit("Kerbin", 100e3, 2), K, roundTheMun ? Stop.Orbit("Mun", 60e3, 2) : Stop.Ground("Mun"), Stop.Again("K"), Pad), updatedAt);

        private static void AssertFinishesAsItStarted(LoopFlight l, double updatedAt)
        {
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * lasts, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + updatedAt * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.98 * lasts; ut += lasts / 23.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Equal(was, Assert.Single(FirstPassLandingTests.ShipsAt(after, ut).Values), 0);
            }
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= leftUT + 0.99 * lasts);
        }

        private static readonly Dictionary<string, Func<Stop[]>> NeverTimedToEveryDock = new Dictionary<string, Func<Stop[]>>
        {
            ["to a second station and back"] = () => new[] { Pad, K, Stop.Ground("Mun"), Stop.Again("K"), L, Stop.Again("K") },
            ["to a second station and home"] = () => new[] { Pad, K, Stop.Ground("Mun"), Stop.Again("K"), L, Pad },
            ["to the Mun twice"] = () => new[] { Pad, K, Stop.Ground("Mun"), Stop.Again("K"), Stop.Ground("Mun"), Stop.Again("K"), L },
            ["from an orbit round the Mun"] = () => new[] { Stop.Orbit("Mun", 60e3, 2), K, Stop.Ground("Mun"), Stop.Again("K"), L },
            ["by way of Duna, begun in an orbit"] = () => new[] { Stop.Orbit("Kerbin", 100e3, 2), K, Stop.Ground("Duna"), Stop.Again("K"), L },
        };

        public static IEnumerable<object[]> NeverTimedToEveryDockNames => NeverTimedToEveryDock.Keys.Select(k => new object[] { k });

        // catches: a flight that nothing times once its docks back are stops of their own, which then flew as recorded: it missed
        // every station and jumped at the edge of the Mun, where it had met most of its places. Begun in an orbit and by way of
        // another planet it is no trip of three docks either.
        [Theory]
        [MemberData(nameof(NeverTimedToEveryDockNames))]
        public void AFlightNothingTimesToEveryDock_LaunchesAsBefore(string flight)
        {
            LoopFlight l = Play(NeverTimedToEveryDock[flight]());
            Assert.Contains(l.Trip().Stops, s => s.ComesBack);
            Assert.Equal(!flight.StartsWith("by way of Duna"), log.Exists(x => x.Contains("[Mission]") && x.Contains("(method=none): both docks are read as one stop")));
            double[] launches = RuleAudit.Run(l, 2).Launches.Select(x => x.LaunchUT).ToArray();
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT + 1000.0 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            double[] before = RuleAudit.Run(l.Reload(l.Mission.LoopAnchorUT), 2).Launches.Select(x => x.LaunchUT).ToArray();
            Assert.Equal(before.Length, launches.Length);
            for (int i = 0; i < before.Length; i++)
                Assert.Equal(before[i], launches[i], 3);
        }

        // catches: a route that waits 430 days until the Mun, both stations and the launch site stand as recorded, where it launched
        // about every 5 days and missed one dock.
        [Fact]
        public void ARouteNothingTimesToEveryDock_KeepsLaunchingOften()
        {
            LoopFlight l = Play(NeverTimedToEveryDock["to a second station and back"]()).AsRoute();
            Assert.True(l.Refusal == null, l.Refusal);
            List<double> launches = RuleAudit.Run(l, 3).Launches.Select(x => x.LaunchUT).ToList();
            Assert.InRange(launches[2] - launches[0], 1.0, 20.0 * 21600.0);
        }
    }
}
