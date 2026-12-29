using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary><see cref="RescaledTable"/> and <see cref="JnsqTable"/>: the numbers hold together the way the game works them out,
    /// and the flights of <see cref="RescaledFlights"/> are ones a ship could fly there.</summary>
    [Collection("Sequential")]
    public class RescaledTableTests : IDisposable
    {
        private const double ZupDeg = 137.0;
        private readonly ITestOutputHelper output;

        public RescaledTableTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static string S(FormattableString s) => FormattableString.Invariant(s);
        private static bool Same(double a, double b, double within) => a == b || Math.Abs(a - b) <= within * Math.Max(Math.Abs(a), Math.Abs(b));

        private static LoopWorldBody[] Table(string system) => system == RescaledFlights.Jnsq ? JnsqTable.Bodies()
            : RescaledTable.Stock(system == RescaledFlights.Ten ? RescaledTable.Ten : RescaledTable.TwoAndAHalf);

        public static IEnumerable<object[]> Systems => RescaledFlights.Systems.Select(s => new object[] { s });

        // catches: a mistyped element, or one the scaling missed: a body that leaves its parent's sphere or comes down on it.
        [Theory]
        [MemberData(nameof(Systems))]
        public void EveryBody_StaysInsideItsParentsSphere(string system)
        {
            Dictionary<string, LoopWorldBody> t = Table(system).ToDictionary(b => b.Name, StringComparer.Ordinal);
            Assert.Equal(system == RescaledFlights.Jnsq ? 32 : 17, t.Count);
            var wrong = new List<string>();
            foreach (LoopWorldBody b in t.Values.Where(b => b.Parent != null))
            {
                LoopWorldBody p = t[b.Parent];
                if (!(b.Sma * (1.0 + b.Ecc) + b.Soi < p.Soi)) wrong.Add(b.Name + " leaves the sphere of " + p.Name);
                if (!(b.Sma * (1.0 - b.Ecc) - b.Soi > p.Radius + p.AtmosphereDepth)) wrong.Add(b.Name + " comes down on " + p.Name);
                if (!(b.Radius + b.AtmosphereDepth < b.Soi)) wrong.Add(b.Name + " is wider than its sphere");
                if (!Same(b.Soi, OuterPlanetsTable.Sphere(b, p), 1e-4))
                    wrong.Add(S($"{b.Name}'s sphere is {b.Soi:R}, worked out {OuterPlanetsTable.Sphere(b, p):R}"));
                if (b.TidallyLocked && !Same(b.RotationPeriod, OuterPlanetsTable.Period(b, p), 1e-4))
                    wrong.Add(S($"{b.Name} turns in {b.RotationPeriod:R}, goes round in {OuterPlanetsTable.Period(b, p):R}"));
            }
            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        }

        // The numbers the two authors give: a Kerbin of 1,500 km with 91 km of air, and one of 1,600 km with 80 km, 12 hours and 365 days.
        // catches: a system that is not the one the mod makes.
        [Fact]
        public void TheHomePlanet_IsTheOneTheModDescribes()
        {
            LoopWorldBody larger = Table(RescaledFlights.TwoAndAHalf).Single(b => b.Name == "Kerbin");
            Assert.Equal(1500000.0, larger.Radius);
            Assert.Equal(91000.0, larger.AtmosphereDepth, 0);
            Assert.True(Same(OuterPlanetsTable.OneG, larger.Mu / (larger.Radius * larger.Radius), 1e-3));
            Assert.Equal(126000.0, Table(RescaledFlights.Ten).Single(b => b.Name == "Kerbin").AtmosphereDepth, 0);

            LoopWorldBody[] jnsq = JnsqTable.Bodies();
            LoopWorldBody home = jnsq.Single(b => b.Name == "Kerbin");
            double year = OuterPlanetsTable.Period(home, jnsq.Single(b => b.Name == "Sun"));
            Assert.Equal(365.0, year / 43200.0, 3);
            Assert.Equal(43200.0, 1.0 / (1.0 / home.RotationPeriod - 1.0 / year), 3);
        }

        // The checker counts years as the game does: rounds of the home planet.
        // catches: a flight that leaves every 19 of its years held to be too rare in a system where a year is longer.
        [Fact]
        public void AYear_IsOneRoundOfTheHomePlanet()
        {
            using (LoopWorld stock = LoopWorld.Stock())
                Assert.True(Same(Situations.YearSeconds, Situations.YearSecondsOf(stock), 1e-12));
            using (LoopWorld larger = RescaledFlights.World(RescaledFlights.TwoAndAHalf))
                Assert.True(Same(Math.Sqrt(2.5) * Situations.YearSeconds, Situations.YearSecondsOf(larger), 1e-9));
        }

        // Split rule 4 goes by the name of a body alone and holds stock's numbers for it; the design (design-split-rule-v4.md 3.1) says a
        // body of another size does not count as known. It stays as it is: a rule change is a new version, and version 5 reads the
        // running game's bodies (SplitRuleV4JudgmentTests.OwnBodies.cs).
        // catches: nobody noticing that a path that falls back on a larger Kerbin still reads as an orbit there.
        [Fact]
        public void SplitRule4_TakesALargerKerbinForTheStockOne()
        {
            LoopWorldBody home = JnsqTable.Bodies().Single(b => b.Name == "Kerbin");
            double high = home.Radius + 100e3, low = home.Radius - 700e3; // a ship at the top of its climb
            var climb = new SplitRuleV4.MeasuredFact
            {
                Sma = 0.5 * (high + low), PeriapsisRadius = low, ApoapsisRadius = high, Closed = true,
            };
            Assert.True(climb.PeriapsisRadius < home.Radius);
            SplitRuleV4.Body taken = SplitRuleV4.BodyOf("Kerbin");
            Assert.True(climb.PeriapsisRadius > taken.Floor);
            Assert.False(SplitRuleV4.BodyOf("Lindor").Known);
        }

        public static IEnumerable<object[]> Flights => RescaledMatrixTests.Rows.Select(r => r.Name).Distinct().Select(n => new object[] { n });

        // catches: parts that do not meet in place, time or speed; a landing or a dock beside the place asked for. A gap of the
        // matrix is then the game's and not the forge's.
        [Theory]
        [MemberData(nameof(Flights))]
        public void AFlight_IsOneAShipCouldHaveFlown(string name)
        {
            using (LoopWorld world = RescaledFlights.World(RescaledFlights.SystemOf(name), ZupDeg))
            {
                var check = new ForgedFlightCheck(world, ZupDeg, output);
                ForgedFlight f = RescaledFlights.Make(world, name);
                f.AddStationsTo(world);
                check.PartsMeet(f);
                check.RecordingsHoldTheFlight(f);
                check.ItineraryIsAsAsked(f, RescaledFlights.Get(name).Stops());
            }
        }
    }
}
