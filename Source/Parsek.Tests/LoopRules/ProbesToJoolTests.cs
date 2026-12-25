using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Holds the made-up flight of <see cref="ProbesToJool"/> to what could have been flown.</summary>
    [Collection("Sequential")]
    public class ProbesToJoolTests : IDisposable
    {
        private const double ZupDeg = 37.0;
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public ProbesToJoolTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            world?.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void EveryPartMeetsTheNext_AndTheRowsHoldThem()
        {
            world = LoopWorld.Stock();
            var made = new ProbesToJool(world, ProbesToJool.All);
            var check = new ForgedFlightCheck(world, 0.0, output);
            foreach (ForgedShip p in made.LetGo)
            {
                ForgedFlight way = made.WayOf(p);
                foreach (FlightForge.Piece x in way.Pieces)
                    output.WriteLine(FormattableString.Invariant($"{p.Name} {x.Kind} {x.Body} {x.StartUT:F1} {x.EndUT:F1} burn {x.BurnAtStart:F1} sma {x.Conic.Sma:E5} e {x.Conic.Ecc:F5} pe {x.Conic.PeR:F0}"));
                foreach (Recording r in made.RowsOf(p))
                    output.WriteLine(FormattableString.Invariant($"  row {r.RecordingId.Substring(0, 6)} {r.StartUT:F1} {r.EndUT:F1} chain {r.ChainId ?? "-"}"));
                check.PartsMeet(way);
                check.RecordingsHoldTheFlight(way);
            }
        }
    }
}
