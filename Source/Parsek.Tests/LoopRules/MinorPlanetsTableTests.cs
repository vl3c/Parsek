using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary><see cref="MinorPlanetsTable"/>: the numbers hold together the way the game works them out, and
    /// <see cref="LoopWorld"/> gives them back.</summary>
    [Collection("Sequential")]
    public class MinorPlanetsTableTests
    {
        private static string S(FormattableString s) => FormattableString.Invariant(s);

        private static bool Same(double a, double b, double within) => a == b || Math.Abs(a - b) <= within * Math.Max(Math.Abs(a), Math.Abs(b));

        // catches: a mistyped element: a body that leaves its parent's sphere or comes down on it, a moon that meets its
        // neighbour, or a sphere the game would not work out.
        [Fact]
        public void EveryBody_StaysInsideItsParentsSphere()
        {
            Dictionary<string, LoopWorldBody> t = MinorPlanetsTable.StockOuterAndMinorPlanets().ToDictionary(b => b.Name, StringComparer.Ordinal);
            Assert.Equal(47, t.Count);
            Assert.Equal(15, MinorPlanetsTable.Names.Distinct().Count());
            var wrong = new List<string>();
            foreach (LoopWorldBody b in MinorPlanetsTable.Names.Select(n => t[n]))
            {
                LoopWorldBody p = t[b.Parent];
                if (!(b.Sma * (1.0 + b.Ecc) + b.Soi < p.Soi)) wrong.Add(b.Name + " leaves the sphere of " + p.Name);
                if (!(b.Sma * (1.0 - b.Ecc) - b.Soi > p.Radius + p.AtmosphereDepth)) wrong.Add(b.Name + " comes down on " + p.Name);
                if (!(b.Radius + b.AtmosphereDepth < b.Soi)) wrong.Add(b.Name + " is wider than its sphere");
                if (!MinorPlanetsTable.OwnSphere.Contains(b.Name) && !Same(b.Soi, OuterPlanetsTable.Sphere(b, p), 1e-6))
                    wrong.Add(S($"{b.Name}'s sphere is {b.Soi:R}, worked out {OuterPlanetsTable.Sphere(b, p):R}"));
                if (b.TidallyLocked && !Same(b.RotationPeriod, OuterPlanetsTable.Period(b, p), 1e-6))
                    wrong.Add(S($"{b.Name} turns in {b.RotationPeriod:R}, goes round in {OuterPlanetsTable.Period(b, p):R}"));
            }
            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        }

        // catches: a table that changes a body of the stock game or of Outer Planets Mod.
        [Fact]
        public void TheOtherBodies_AreThoseOfOuterPlanetsMod()
        {
            string[] others = MinorPlanetsTable.StockOuterAndMinorPlanets().Select(b => b.Name).Except(MinorPlanetsTable.Names).ToArray();
            Assert.Equal(OuterPlanetsTable.StockAndOuterPlanets().Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal), others.OrderBy(n => n, StringComparer.Ordinal));
        }

        // The order lane FFL-4 printed on the install with Outer Planets Mod alone (`2026-12-24_0723`).
        // catches: a rule that is not the game's: a forged station would stand at another body.
        [Fact]
        public void TheRuleForTheNumbers_GivesTheOrderTheGamePrintedForOuterPlanetsMod()
        {
            Assert.Equal(new[]
            {
                "Sun", "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Duna", "Ike", "Jool", "Laythe", "Vall", "Bop", "Tylo", "Gilly", "Pol", "Dres",
                "Eeloo", "Sarnus", "Hale", "Ovok", "Slate", "Tekto", "Urlum", "Polta", "Priax", "Wal", "Tal", "Neidon", "Thatmo", "Nissee", "Plock", "Karen",
            }, MinorPlanetsTable.InGameOrder(OuterPlanetsTable.StockAndOuterPlanets()).Select(b => b.Name));
            Assert.Equal(19, MinorPlanetsTable.GameNumber("Zore"));
        }

        // Geito goes round the Sun backwards and almost falls into it; its angle is given in hundreds of radians.
        // catches: a world that cannot place a body on such an orbit.
        [Fact]
        public void TheWorld_GivesTheTableBack()
        {
            LoopWorldBody[] table = MinorPlanetsTable.StockOuterAndMinorPlanets();
            using (LoopWorld w = MinorPlanetsTable.World(137.0))
                foreach (LoopWorldBody b in table.Where(b => MinorPlanetsTable.Names.Contains(b.Name)))
                {
                    Assert.Equal(b.Mu, w.Bodies.GravParameter(b.Name));
                    Assert.Equal(b.Parent, w.Bodies.ReferenceBodyName(b.Name));
                    Assert.Equal(b.Soi, w.Bodies.SoiRadius(b.Name));
                    double period = w.Bodies.OrbitPeriod(b.Name);
                    Vector3d At(double ut) => w.BodyPos(b.Name, ut) - w.BodyPos(b.Parent, ut);
                    double low = b.Epoch - b.MeanAnomalyAtEpoch / (2.0 * Math.PI) * period;
                    Assert.True(Same(At(low).magnitude, b.Sma * (1.0 - b.Ecc), 1e-6), b.Name + " is not at its lowest point");
                    Assert.True(Same(At(low + period / 2.0).magnitude, b.Sma * (1.0 + b.Ecc), 1e-6), b.Name + " is not at its highest point");
                    double turn = Vector3d.Cross(At(low), At(low + period / 100.0)).z;
                    Assert.True(turn > 0.0 == b.IncDeg < 90.0, b.Name + " goes round the wrong way");
                }
        }
    }
}
