using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary><see cref="OuterPlanetsTable"/>: the numbers hold together the way the game works them out, <see cref="LoopWorld"/>
    /// gives them back, and the route simulator's own table (<c>tools/route-simulator/src/bodies.json</c>) has the same ones.</summary>
    [Collection("Sequential")]
    public class OuterPlanetsTableTests
    {
        private readonly ITestOutputHelper output;

        public OuterPlanetsTableTests(ITestOutputHelper output) { this.output = output; }

        private static string S(FormattableString s) => FormattableString.Invariant(s);

        private static bool Same(double a, double b, double within) => a == b || Math.Abs(a - b) <= within * Math.Max(Math.Abs(a), Math.Abs(b));

        // catches: a mistyped element: a moon that leaves its planet's sphere, or a sphere or a turn the game would not work out.
        [Fact]
        public void EveryBody_StaysInsideItsParentsSphere()
        {
            Dictionary<string, LoopWorldBody> t = OuterPlanetsTable.StockAndOuterPlanets().ToDictionary(b => b.Name, StringComparer.Ordinal);
            Assert.Equal(32, t.Count);
            Assert.All(OuterPlanetsTable.Names, n => Assert.True(t.ContainsKey(n), n));
            var wrong = new List<string>();
            foreach (LoopWorldBody b in t.Values.Where(b => b.Parent != null))
            {
                LoopWorldBody p = t[b.Parent];
                if (!(b.Sma * (1.0 + b.Ecc) + b.Soi < p.Soi)) wrong.Add(b.Name + " leaves the sphere of " + p.Name);
                if (!(b.Sma * (1.0 - b.Ecc) - b.Soi > p.Radius + p.AtmosphereDepth)) wrong.Add(b.Name + " comes down on " + p.Name);
                if (!(b.Radius + b.AtmosphereDepth < b.Soi)) wrong.Add(b.Name + " is wider than its sphere");
                // Hale's and Ovok's configs write a sphere of their own.
                if (b.Name != "Hale" && b.Name != "Ovok" && !Same(b.Soi, OuterPlanetsTable.Sphere(b, p), 1e-6))
                    wrong.Add(S($"{b.Name}'s sphere is {b.Soi:R}, worked out {OuterPlanetsTable.Sphere(b, p):R}"));
                if (b.TidallyLocked && !Same(b.RotationPeriod, OuterPlanetsTable.Period(b, p), 1e-6))
                    wrong.Add(S($"{b.Name} turns in {b.RotationPeriod:R}, goes round in {OuterPlanetsTable.Period(b, p):R}"));
                output.WriteLine(S($"{b.Name} round {b.Parent}: sphere {b.Soi / 1000.0:F0} km, {OuterPlanetsTable.Period(b, p) / 21600.0:F2} days"));
            }
            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        }

        // Tal is the one moon of a moon: its place is the sum of three orbits.
        // catches: a table the world cannot give back, a parent left out of a sum, a moon taken for a planet.
        [Fact]
        public void TheWorld_GivesTheTableBack()
        {
            LoopWorldBody[] table = OuterPlanetsTable.StockAndOuterPlanets();
            using (LoopWorld w = OuterPlanetsTable.World(137.0))
            {
                Assert.Equal("Sun", w.Root);
                Assert.Equal(new[] { "Tal", "Wal", "Urlum", "Sun" }, MissionPeriodicity.AncestorChain("Tal", w.Bodies));
                Assert.Equal("Sarnus", w.Bodies.ReferenceBodyName("Eeloo"));
                foreach (LoopWorldBody b in table)
                {
                    CelestialBody c = w[b.Name];
                    Assert.Equal(b.Mu, w.Bodies.GravParameter(b.Name));
                    Assert.Equal(b.Radius, w.Bodies.Radius(b.Name));
                    Assert.Equal(b.Parent, w.Bodies.ReferenceBodyName(b.Name));
                    Assert.True(Same(b.RotationPeriod, w.Bodies.RotationPeriod(b.Name), 1e-6), b.Name + " turns");
                    if (b.Parent == null) continue;
                    Assert.Equal(b.Soi, w.Bodies.SoiRadius(b.Name));
                    Assert.Equal(new[] { b.Sma, b.Ecc, b.IncDeg, b.LanDeg, b.ArgPeDeg, b.MeanAnomalyAtEpoch, b.Epoch },
                        new[] { c.orbit.semiMajorAxis, c.orbit.eccentricity, c.orbit.inclination, c.orbit.LAN, c.orbit.argumentOfPeriapsis, c.orbit.meanAnomalyAtEpoch, c.orbit.epoch });
                    double period = w.Bodies.OrbitPeriod(b.Name);
                    Assert.True(Same(period, OuterPlanetsTable.Period(b, table.Single(p => p.Name == b.Parent)), 1e-9), b.Name + " goes round");
                    Vector3d At(double ut) => w.BodyPos(b.Name, ut) - w.BodyPos(b.Parent, ut);
                    double low = b.Epoch - b.MeanAnomalyAtEpoch / (2.0 * Math.PI) * period;
                    Assert.True(Same(At(low).magnitude, b.Sma * (1.0 - b.Ecc), 1e-6), b.Name + " is not at its lowest point");
                    Assert.True(Same(At(low + period / 2.0).magnitude, b.Sma * (1.0 + b.Ecc), 1e-6), b.Name + " is not at its highest point");
                }
            }
        }

        // The simulator rounds stock's numbers to fewer places and has no starting angle of the ground (initialRotation).
        // catches: a number that is changed on one side only, so the page shows another system than the tests judge.
        [Fact]
        public void TheRouteSimulator_HasTheSameBodies()
        {
            string file = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "tools", "route-simulator", "src", "bodies.json");
            var json = (Dictionary<string, object>)MiniJson.ParseValue(File.ReadAllText(file));
            var page = new Dictionary<string, object>((Dictionary<string, object>)json["stock"], StringComparer.Ordinal);
            foreach (KeyValuePair<string, object> b in (Dictionary<string, object>)json["opm"]) page[b.Key] = b.Value;
            LoopWorldBody[] table = OuterPlanetsTable.StockAndOuterPlanets();
            Assert.Equal(table.Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal), page.Keys.OrderBy(n => n, StringComparer.Ordinal));
            var wrong = new List<string>();
            foreach (LoopWorldBody b in table)
            {
                var o = (Dictionary<string, object>)page[b.Name];
                double N(string key) => o.TryGetValue(key, out object v) && v != null ? Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) : double.NaN;
                void Is(string what, double mine, double theirs, double within = 1e-7)
                {
                    if (!Same(mine, theirs, within)) wrong.Add(S($"{b.Name} {what}: {mine:R}, on the page {theirs:R}"));
                }
                Is("radius", b.Radius, N("R"));
                Is("air", b.AtmosphereDepth, N("air"));
                Is("gravity", b.Mu, o.ContainsKey("gm") ? N("gm") : N("g") * OuterPlanetsTable.OneG * b.Radius * b.Radius);
                Assert.Equal(b.Parent, o["par"]);
                if (b.Parent == null) continue;
                Is("semi-major axis", b.Sma, N("a"));
                Is("eccentricity", b.Ecc, N("e"));
                Is("inclination", b.IncDeg, N("inc"));
                Is("node", b.LanDeg, N("lan"));
                Is("argument", b.ArgPeDeg, N("arg"));
                Is("mean anomaly", b.MeanAnomalyAtEpoch, N("M0"));
                Is("epoch", b.Epoch, o.ContainsKey("epoch") ? N("epoch") : 0.0);
                if (o.ContainsKey("soi")) Is("sphere", b.Soi, N("soi"), 1e-5);
                if (double.IsNaN(N("rot"))) { if (!b.TidallyLocked) wrong.Add(b.Name + " is tied to its orbit on the page only"); }
                else if (b.TidallyLocked) wrong.Add(b.Name + " is not tied to its orbit on the page");
                else Is("turn", b.RotationPeriod, N("rot"));
            }
            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        }
    }
}
