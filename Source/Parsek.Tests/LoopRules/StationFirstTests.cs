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

        private LoopFlight Play(params Stop[] stops)
        {
            LoopFlight.ResetProduct();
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
            LoopFlight l = ForgedFlights.Play(world, name, false);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * lasts, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + 0.4 * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.98 * lasts; ut += lasts / 23.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Equal(was, Assert.Single(FirstPassLandingTests.ShipsAt(after, ut).Values), 0);
            }
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= leftUT + 0.99 * lasts);
        }
    }
}
