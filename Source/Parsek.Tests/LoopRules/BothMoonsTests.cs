using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that stop at both moons of Kerbin, straight from the one to the other or by way of Kerbin, and meet a station or stand on the ground
    /// on the way (docs/dev/route-and-loop-rules.md section 7): the ship waits at each stop until the next one is in place.</summary>
    [Collection("Sequential")]
    public class BothMoonsTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public BothMoonsTests()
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

        // Upper case: a station (K, L round Kerbin, M, V round the Mun, N, O round Minmus), lower case: the ground of the Mun or Minmus.
        private static Stop StopAt(char at, double tilt)
        {
            switch (at)
            {
                case 'K': return Stop.Station("K", "Kerbin", 200e3, tilt);
                case 'L': return Stop.Station("L", "Kerbin", 320e3, tilt);
                case 'M': return Stop.Station("M", "Mun", 50e3, tilt);
                case 'V': return Stop.Station("V", "Mun", 90e3, tilt);
                case 'N': return Stop.Station("N", "Minmus", 30e3, tilt);
                case 'O': return Stop.Station("O", "Minmus", 60e3, tilt);
                case 'm': return Stop.Ground("Mun");
                case 'n': return Stop.Ground("Minmus");
                default: throw new ArgumentException(at.ToString());
            }
        }

        // From the launch pad to each of the stops and down to Kerbin.
        private LoopFlight Fly(string stops, double tilt, bool route, Stop last = null)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            var way = new List<Stop> { Stop.Ground("Kerbin", -0.0972, -74.5577) };
            for (int i = 0; i < stops.Length; i++)
                way.Add(stops.IndexOf(stops[i]) < i && char.IsUpper(stops[i]) ? Stop.Again(stops[i].ToString()) : StopAt(stops[i], tilt));
            way.Add(last ?? Stop.Ground("Kerbin"));
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, way.ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(log, l => l.Contains(last == null ? "method=each-stop" : "method=tour"));
            return f;
        }

        // catches: launches timed for the two moons alone, which pass 175 to 1,600 km beside the station; one that leaves for a moon it cannot reach (a
        // step at the moon's edge, or the whole flight left to that other timing); and a wait of 200 to 1,500 days for all to stand as recorded.
        [Theory]
        [InlineData("MN", 0.2, false, 40.0)]
        [InlineData("NM", 0.2, false, 40.0)]
        [InlineData("MNV", 0.2, false, 80.0)]
        [InlineData("nMK", 0.2, false, 50.0)]
        [InlineData("KMN", 0.2, true, 30.0)]
        [InlineData("MKN", 0.2, true, 30.0)]
        [InlineData("NmM", 0.2, false, 90.0)]
        [InlineData("mnN", 0.2, false, 50.0)]
        [InlineData("MKN", 4.0, true, 120.0)]
        // The way to a tilted station of Kerbin or from it is turned about that one's axis: aimed at the moon as if it were turned about the pole, it jumps
        // by up to 30 km, and the ground at the moon's end of it by 1 km.
        [InlineData("MNK", 4.0, false, 200.0)]
        [InlineData("NmK", 4.0, true, 120.0)]
        // Down from it to the landing place at home, which comes round about the pole: a search that counts the station's passes by its lap, though the turned path
        // meets it a little later each time, looks at the wrong ones and leaves out 20 years.
        [InlineData("MNK", 10.0, false, 150.0)]
        [InlineData("MNK", 25.0, false, 150.0)]
        // Where that moon is in reach twice in a lap only.
        [InlineData("mKN", 4.0, false, 120.0)]
        public void EveryDockIsMet(string stops, double tilt, bool route, double mostDays) => AssertMet(Fly(stops, tilt, route), 5, mostDays);

        // On from both moons to a station round Duna, or its ground.
        // catches: a way between two moons that nothing aims (the whole flight is then not read at all), and a station at the aimed moon that no part of the
        // flight is found to hold: 760 to 830 km beside the stations and a step of 40 to 860 times a moon's space.
        [Theory]
        [InlineData("mn", 0.2, 0.0, false)]
        [InlineData("nm", 0.2, 0.0, true)]
        [InlineData("mn", 0.2, double.NaN, false)]
        [InlineData("Mn", 0.2, 0.0, true)]
        [InlineData("mN", 0.2, 0.0, true)]
        [InlineData("MN", 0.2, 0.0, false)]
        [InlineData("NM", 6.0, 5.0, false)]
        [InlineData("KmN", 0.0, 0.0, true)]
        public void ThenOnToDuna_EveryDockIsMet(string stops, double tilt, double tiltThere, bool route)
        {
            LoopFlight f = Fly(stops, tilt, route, double.IsNaN(tiltThere) ? Stop.Ground("Duna") : Stop.Station("D", "Duna", 100e3, tiltThere));
            AssertMet(f, 5, 1000.0);
        }

        // Three stations to wait for, and for weeks no time at which the ship reaches Minmus with all of them.
        // catches: the last such time taken all the same, a jump of 20 to 40 times the size of Minmus' space at its edge on one launch in ten.
        [Theory]
        [InlineData("MVN", 0.2, true, "Duna", 24)]
        [InlineData("MVNO", 0.2, false, "Eve", 8)]
        [InlineData("KMVN", 0.2, false, "Duna", 24)]
        public void ThenOnward_WhereMinmusIsInReachAtNoTime_NoLaunchJumpsAtItsEdge(string stops, double tilt, bool route, string to, int launches)
        {
            LoopFlight f = Fly(stops, tilt, route, Stop.Station("D", to, 150e3, 0.0));
            AuditResult audit = RuleAudit.Run(f, launches, f.NowUT);
            Assert.Equal(launches, audit.Launches.Count);
            Assert.True(audit.WorstEdgeFraction < 0.1 && audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0, audit.Table());
        }

        // catches: the ship on its way at the update from 1.0.6 put onto the new times in the middle of its flight.
        [Theory]
        [InlineData("mn", 0.03)]
        [InlineData("MN", 0.5)]
        [InlineData("NM", 0.95)]
        public void OnToDuna_TheShipUnderWayAtTheUpdate_FinishesAsItStarted(string stops, double part)
        {
            LoopFlight f = Fly(stops, 0.2, false, Stop.Station("D", "Duna", 100e3, 0.0));
            double onUT = f.Mission.LoopAnchorUT, span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT, bool savedBy106 = true)
            {
                f.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = f.Reload(loadUT, savedByThisBuild: !savedBy106);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            double leftUT = LaunchTable.First(before.Unit.EarlierRun.Unit, 3)[2].UT, updatedUT = leftUT + part * span;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.9 * span; ut += span / 97.0)
                Assert.Equal(FirstPassLandingTests.ShipsAt(before, ut).Values.First(), FirstPassLandingTests.ShipsAt(after, ut).Values.First(), 0);
            AuditResult audit = RuleAudit.Run(At(updatedUT, updatedUT + 2.0 * span, savedBy106: false), 3);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0 && audit.WorstJump < 100.0, audit.Table());
        }

        // catches: a flight to one moon that nothing times, or a whole number of periods does, 1,600 km beside its tilted station.
        [Theory]
        [InlineData("NKn", 0.2, false, 60.0)]
        [InlineData("NKN", 4.0, false, 60.0)]
        [InlineData("MKM", 4.0, true, 20.0)]
        [InlineData("MKV", 4.0, false, 20.0)]
        public void ToOneMoonTwiceByWayOfATiltedStation_EveryDockIsMet(string stops, double tilt, bool route, double mostDays) => AssertMet(Fly(stops, tilt, route), 5, mostDays);

        // catches: a launch that jumps 38 times the size of Minmus' space at its edge. The station there comes round nearly in step with the days the moons
        // stand well, so for some 100 days none of them has it where the ship can turn to it.
        [Fact]
        public void WhereTheMoonsAndTheStationStandWellForNoTime_TheShipLeavesAtTheOneThatLacksLeast()
            => AssertMet(Fly("MVN", 0.2, true), 12, 80.0);

        private static void AssertMet(LoopFlight f, int launches, double mostDays)
        {
            AuditResult audit = RuleAudit.Run(f, launches, f.NowUT);
            Assert.Equal(launches, audit.Launches.Count);
            // Landed too it waits for as long as the next stop takes to be there.
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
        }
    }
}
