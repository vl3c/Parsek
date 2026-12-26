using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights that undock from a base on the ground and dock with a station at another planet, from the base of every stock
    /// planet and moon that has ground, made up and played through the product. The base turns with its ground, so the flight
    /// is turned and timed like one from bare ground (docs/dev/route-and-loop-rules.md sections 8 and 10).
    /// </summary>
    [Collection("Sequential")]
    public class BaseToPlanetTests : IDisposable
    {
        private const int Launches = 5;
        /// <summary>How sharply a ship may turn at the edge of its own planet's space.</summary>
        private const double DepartureCornerDeg = 90.0;

        private static readonly string[] Bases =
        {
            "Moho", "Eve", "Gilly", "Mun", "Minmus", "Duna", "Ike", "Dres", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo",
        };

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public BaseToPlanetTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        // 0 laps: straight up and away. A part of a lap and just over one leave no low orbit to wait in.
        public static IEnumerable<object[]> EveryBase()
            => Bases.SelectMany(b => new[] { 0.0, 0.4, 1.05, 3.0 }.Select(laps => new object[] { b, laps, false }))
                .Concat(Bases.Select(b => new object[] { b, 0.0, true }));

        private double LowOrbit(string body)
            => Math.Max(body == "Gilly" ? 10e3 : 20e3, world.Row(body).AtmosphereDepth + 20e3);

        // catches: a base taken for a station in orbit, so that its flight leaves in the recorded direction whatever the window,
        // with a corner of up to 180 degrees and a step of a whole sphere at the planet's edge, or misses its station.
        [Theory]
        [MemberData(nameof(EveryBase))]
        public void ItLeavesItsPlanetTheWayTheWindowNeeds_AndDocks(string body, double laps, bool route)
        {
            string home = world.ParentOf(body) == world.Root ? body : world.ParentOf(body);
            Stop station = home == "Kerbin" ? Stop.Station("D", "Duna", 60e3) : Stop.Station("K", "Kerbin", 150e3);
            var stops = new List<Stop> { Stop.AtBase(body + " Base", body, 5.0, 40.0), station };
            if (laps > 0.0)
                stops.Insert(1, Stop.Orbit(body, LowOrbit(body), laps));
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops.ToArray());
            made.Name = body;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, Launches);
            string said = string.Format(CultureInfo.InvariantCulture, "{0} laps={1} route={2} edge {3:F5}\n{4}", body, laps, route, audit.WorstEdgeFraction, audit.Table());
            output.WriteLine(said);
            Assert.Equal(Launches, audit.Launches.Count);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 5.0 && audit.Worst(LoopEventKind.Dock) < 5.0, said);
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && !r.Event.Entering && r.Event.Body == home))
                Assert.True(r.Reason == null && r.SphereFraction < Situations.EdgeStepSpheres && r.CornerDeg < DepartureCornerDeg, said);
        }
    }
}
