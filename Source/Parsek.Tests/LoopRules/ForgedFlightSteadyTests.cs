using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A made-up flight a lane flies comes out the same on every machine. The lane's times are worked out on one (mono) and flown
    /// on another (Windows), whose last digits differ; where the search for the flight's times hangs on them, the game flies another
    /// flight than the lane waits for (FFL-101, 2026-12-25: 670 s apart). Here a rounding error is put on every edge place.
    /// </summary>
    [Collection("Sequential")]
    public class ForgedFlightSteadyTests : IDisposable
    {
        private static readonly Regex Injected = new Regex("^injectedRecordings\\s*=\\s*\"forged-([^\"]+)\"", RegexOptions.Multiline);

        public ForgedFlightSteadyTests() { LoopFlight.ResetProduct(); }

        public void Dispose()
        {
            ForgeTransfer.ShakeForTesting = 0.0;
            LoopFlight.ResetProduct();
        }

        /// <summary>The flights with stock planets the committed lanes fly.</summary>
        public static IEnumerable<object[]> Flown()
        {
            string lanes = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "harness", "scenarios"));
            return Directory.GetFiles(lanes, "*.toml")
                .SelectMany(f => Injected.Matches(File.ReadAllText(f)).Cast<Match>().Select(m => m.Groups[1].Value))
                .Distinct().Intersect(ForgedFlights.Names).OrderBy(n => n, StringComparer.Ordinal).Select(n => new object[] { n });
        }

        [Theory]
        [MemberData(nameof(Flown))]
        public void ARoundingErrorChangesNoFlight(string name)
        {
            using LoopWorld world = LoopWorld.Stock();
            double End(double shake)
            {
                ForgeTransfer.ShakeForTesting = shake;
                return ForgedFlights.Make(world, name).EndUT;
            }
            double end = End(0.0);
            foreach (double shake in new[] { 1e-14, -1e-14 })
                Assert.InRange(End(shake) - end, -1.0, 1.0);
        }

        [Fact]
        public void TheLanesAreFound() => Assert.True(Flown().Count() > 40);
    }
}
