using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops whose ship stays docked at a station for less time than it can be early there, so that it leaves with the
    /// station only on that one's next pass (MissionRelaunchSchedule.LadderUndocks.cs): that pass is one of the laps
    /// the ship waits docked for the station after it. On made-up flights measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class ShortStayTests : IDisposable
    {
        private readonly LoopWorld world;

        public ShortStayTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop[] Shape(string shape, double stay)
        {
            switch (shape)
            {
                case "back": return new[] { Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3, waitSeconds: stay), Stop.Again("A") };
                case "on": return new[] { Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3, waitSeconds: stay), Stop.Station("C", "Kerbin", 900e3) };
                case "mun": return new[] { Stop.Station("A", "Mun", 40e3), Stop.Station("B", "Mun", 200e3, waitSeconds: stay), Stop.Station("C", "Mun", 400e3) };
                case "high": return new[] { Stop.Station("A", "Kerbin", 700e3), Stop.Station("B", "Kerbin", 2863e3, waitSeconds: stay), Stop.Station("C", "Kerbin", 1500e3) };
                case "short-last": return new[] { Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3), Stop.Station("C", "Kerbin", 900e3, waitSeconds: stay), Stop.Station("D", "Kerbin", 1500e3) };
                default: throw new ArgumentException(shape);
            }
        }

        // catches: the next station met one lap of B late (missed by 1,200 to 3,000 km), a step at the undock, and a
        // ship late at a station held short of the port while the clock waits in the middle of the stay.
        [Theory]
        [InlineData("back", 15.0, 8)]
        [InlineData("back", 25.0, 8)]
        [InlineData("on", 20.0, 8)]
        [InlineData("mun", 20.0, 8)]
        [InlineData("high", 120.0, 16)]
        [InlineData("short-last", 10.0, 8)]
        public void EveryStationIsMet_AndLeftWithoutAStep(string shape, double stay, int launches)
        {
            ForgedFlight forged = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape, stay));
            forged.Name = "short stay, " + shape;
            LoopFlight f = ForgedFlights.Play(world, forged, false);
            Assert.Null(f.Refusal);
            AuditResult audit = RuleAudit.Run(f, launches);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Dock, LoopEventKind.Undock })
                Assert.True(audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
        }
    }
}
