using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that docks with a real station round its target and then with one round a moon there: the ship
    /// stays docked at the first until the moon and the second one are both where the way on leads
    /// (<see cref="OrbitWaitArrivalAim"/>).
    /// </summary>
    [Collection("Sequential")]
    public class StationThenItsMoonsStationTests : IDisposable
    {
        private const int Launches = 12;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationThenItsMoonsStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static readonly Dictionary<string, Stop[]> Flights = new Dictionary<string, Stop[]>
        {
            ["low"] = new[] { Pad, At("A", "Duna", 60e3), At("B", "Ike", 50e3) },
            ["high"] = new[] { Pad, At("A", "Duna", 300e3), At("B", "Ike", 20e3) },
            ["from a station"] = new[] { At("K", "Kerbin", 200e3), At("A", "Duna", 100e3), At("B", "Ike", 50e3) },
            ["tilted there"] = new[] { Pad, At("A", "Duna", 100e3), Stop.Station("B", "Ike", 50e3, 25.0) },
            ["Laythe"] = new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("A", "Jool", 3000e3, 0.0), At("B", "Laythe", 100e3) },
            ["and back"] = new[] { Pad, At("A", "Duna", 100e3), At("B", "Ike", 50e3), At("A", "Duna", 100e3) },
        };

        private static Stop At(string name, string body, double height) => Stop.Station(name, body, height);

        private LoopFlight Played(bool route, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "two stations there";
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private AuditResult Audit(LoopFlight l, int launches)
        {
            AuditResult audit = RuleAudit.Run(l, launches);
            foreach (string s in log.Where(s => s.Contains("station=") && s.Contains("[INFO]")).Select(s => s.Length > 700 ? s.Substring(0, 700) : s).Distinct().Take(12))
                output.WriteLine(s);
            output.WriteLine(audit.Table());
            for (int i = 0; i < launches; i++)
                output.WriteLine("launch " + i + " waits docked " + l.Unit.ArrivalTurnSource?.SecondWait?.Seconds(i).ToString("F0", IC));
            return audit;
        }

        // catches: a flight timed to one of the two stations alone, which misses the other one by up to 1,120 km.
        [Theory]
        [InlineData("low", false)]
        [InlineData("low", true)]
        [InlineData("high", false)]
        [InlineData("from a station", false)]
        [InlineData("tilted there", false)]
        [InlineData("Laythe", false)]
        [InlineData("and back", false)]
        public void EveryLaunchDocksWithBoth(string flight, bool route)
        {
            LoopFlight l = Played(route, Flights[flight]);
            AuditResult audit = Audit(l, Launches);
            Assert.True((l.Unit.ReaimPlan?.MoonAim as OrbitWaitArrivalAim)?.IsDocked);
            Assert.NotNull(l.Unit.ReaimPlan.Value.NextStation);
            Assert.Equal(Launches, audit.Launches.Count);
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            // The way back meets its station with whole laps in the orbit round the moon alone, so it ends a few km off.
            foreach (AuditRow r in audit.Of(LoopEventKind.Dock))
                Assert.True(r.MissMeters < (flight == "and back" && ReferenceEquals(r.Event, audit.Events.Last(e => e.Kind == LoopEventKind.Dock)) ? 15e3 : 5.0), r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason);
            Assert.All(audit.Launches, a => Assert.DoesNotContain(a.Waits, w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 1.0));
        }

        // catches: a launch for which every pass is closed, by the tilt of the first station or by the corner at the moon's edge,
        // and that leaves at once then: it jumped 2,177 km into Ike's space, 1 launch in 7 of the first of these flights.
        [Theory]
        [InlineData(14700000.0, 211025.19984870459, 1.3682699280643229, 2656.97160535351, 76038.975017629084, 5094.790243047657, 1287238.5045919747)]
        [InlineData(10800000.0, 950852.46038197191, 1.2673502952639712, 2901.7911070779855, 25055.34406614273, 2479.9595116264932, 775538.55128378537)]
        // Launch 25 waits for the moon alone. It was drawn docked with the station there all the same, and jumped 644 km off it.
        [InlineData(15400000.0, 1011888.1725319141, 0.9921115229800862, 6884.9981779721556, 197175.76414028919, 6677.7959971492164, 1983858.1574539924)]
        public void EveryLaunchWaits_ThoughNoPassIsWithinTheLimits(
            double fromUT, double height, double tilt, double stay, double moonHeight, double moonStay, double after)
        {
            ForgedFlight f = FlightForge.Forge(world, fromUT, Pad, Stop.Station("A", "Duna", height, tilt, 0.0, stay),
                Stop.Station("B", "Ike", moonHeight, double.NaN, 0.0, moonStay), Stop.Orbit("Duna", after, 2));
            f.Name = "closed passes";
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.NotNull(l.Unit.ReaimPlan?.NextStation);
            const int launches = 45;
            for (int i = 0; i < launches; i++)
                Assert.True(l.Unit.ArrivalTurnSource.SecondWait.Seconds(i) > 0.0, "launch " + i + " does not wait docked");
            AuditResult audit = RuleAudit.Run(l, launches);
            foreach (AuditRow r in audit.Of(LoopEventKind.Edge).Where(r => r.Event.Name.EndsWith("Ike")))
                Assert.True(r.SphereFraction < 0.001, r.Event.Name + " of launch " + r.Launch + " by " + r.SphereFraction.ToString("F4", IC));
            Assert.All(audit.Launches, a => Assert.True(a.WorstJumpMeters < 20000.0,
                "launch " + a.Cycle + " jumps " + a.WorstJumpMeters.ToString("F0", IC) + " m at " + a.WorstJumpReplayUT.ToString("F1", IC)));
            if (fromUT == 15400000.0)
                Assert.Equal(new[] { 25 }, Enumerable.Range(0, launches).Where(i => l.Unit.ArrivalTurnSource.SecondWait.MissesTheNextStation(i)));
        }
    }
}
