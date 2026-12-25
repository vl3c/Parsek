using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The flights of <see cref="MinorPlanetsFlights"/> held to what a ship could have flown, as <see cref="OuterPlanetsFlightsTests"/>
    /// holds those of Outer Planets Mod, so a gap in <see cref="MinorPlanetsMatrixTests"/> is the game's and not the forge's.
    /// </summary>
    [Collection("Sequential")]
    public class MinorPlanetsFlightsTests : IDisposable
    {
        private const double ZupDeg = 137.0;

        private readonly LoopWorld world;
        private readonly ForgedFlightCheck check;

        public MinorPlanetsFlightsTests(ITestOutputHelper output)
        {
            LoopFlight.ResetProduct();
            world = MinorPlanetsTable.World(ZupDeg);
            check = new ForgedFlightCheck(world, ZupDeg, output);
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        public static IEnumerable<object[]> Flights => MinorPlanetsFlights.Names.Select(n => new object[] { n });

        // catches: parts that do not meet in place, time or speed; recordings that part from the flight; a landing or a dock
        // beside the place asked for.
        [Theory]
        [MemberData(nameof(Flights))]
        public void AFlight_IsOneAShipCouldHaveFlown(string name)
        {
            ForgedFlight f = MinorPlanetsFlights.Make(world, name);
            f.AddStationsTo(world);
            check.PartsMeet(f);
            check.RecordingsHoldTheFlight(f);
            check.ItineraryIsAsAsked(f, MinorPlanetsFlights.Get(name).Stops());
        }
    }
}
