using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Where a game's planets are and what their ground is (design 7.2, R7-17).</summary>
    public class RacePlanetPlaceTests
    {
        private static string Differences(Action<RacePlanetPlace> change, string planet = "Minmus")
        {
            RacePlanetPlace here = Copy(planet);
            change(here);
            return string.Join("; ", RacePlanetPlace.Differences(here, RacePlanetPlace.Stock[planet]).Select(d => string.Join(",", d)));
        }

        private static RacePlanetPlace Copy(string planet)
        {
            RacePlanetPlace copy;
            Assert.True(RacePlanetPlace.TryRead(RacePlanetPlace.Stock[planet].AsLine().Split('|'), out copy));
            return copy;
        }

        /// <summary>The frozen table of the split rules has KSP's own numbers, by what flights recorded.</summary>
        [Fact]
        public void TheStockPlaces_AreKsps()
        {
            Assert.Equal(17, RacePlanetPlace.Stock.Count);
            Assert.All(RacePlanetPlace.Stock, planet =>
            {
                RacePlanetPlace place = planet.Value;
                SplitRuleV4.Body body = SplitRuleV4.BodyOf(planet.Key);
                Assert.True(body.Known);
                Assert.Equal(body.Parent ?? "", place.Parent);
                Assert.Equal(new[] { body.Lan, body.ArgPe, body.MeanAnomalyAtEpoch, 0 }, new[] { place.Lan, place.ArgumentOfPeriapsis, place.MeanAnomaly, place.Epoch });
                Assert.Equal(LoopWorld.StockInitialRotationDeg(body.Name), place.StartRotation);
            });
            Assert.Equal(new[] { "Jool", "Sun" }, RacePlanetPlace.Stock.Where(p => !p.Value.HasGround).Select(p => p.Key).OrderBy(p => p));
        }

        [Fact]
        public void EachDifferenceIsNamed()
        {
            Assert.Equal("", Differences(p => { }));
            Assert.Equal("parent,Sarnus,Sun", Differences(p => p.Parent = "Sarnus", "Eeloo"));
            Assert.Equal("ascending node,79,78", Differences(p => p.Lan = 79));
            Assert.Equal("argument of periapsis,0,38", Differences(p => p.ArgumentOfPeriapsis = 0));
            Assert.Equal("first rotation,0,230", Differences(p => p.StartRotation = 0));
            Assert.StartsWith("place on its orbit,", Differences(p => p.MeanAnomaly = 1.2));
            Assert.Equal("epoch,100,0", Differences(p => p.Epoch = 100));
            Assert.Equal("ground,changed by a mod,KSP's own", Differences(p => p.Terrain = "0123456789abcdef"));
            Assert.Equal("ground,none,KSP's own", Differences(p => p.Terrain = RacePlanetPlace.NoGround));
            RacePlanetPlace one = Copy("Mun"), other = Copy("Mun");
            one.Terrain = "0123456789abcdef";
            other.Terrain = "fedcba9876543210";
            Assert.Equal("ground,changed by a mod,changed another way", string.Join(",", RacePlanetPlace.Differences(one, other).Single()));
        }

        /// <summary>A line has seven digits, and an angle is the same a turn further.</summary>
        [Fact]
        public void WhatNobodyCanFeel_IsNoDifference()
        {
            Assert.Equal("", Differences(p => p.Lan += 360.05));
            Assert.Equal("", Differences(p => p.MeanAnomaly -= 2 * Math.PI - 0.001));
            Assert.Equal("", Differences(p => p.Epoch = 0.5));
            // A pack that starts years later: the game's file has the second.
            RacePlanetPlace read, late = new RacePlanetPlace { Parent = "Sun", Epoch = 31542641.784 };
            Assert.True(RacePlanetPlace.TryRead(late.AsLine().Split('|'), out read));
            Assert.Empty(RacePlanetPlace.Differences(late, read));
            Assert.NotEqual("", Differences(p => p.Lan = double.NaN));
        }

        [Theory]
        [InlineData("Sun|0|0|0|0|0")]
        [InlineData("Sun|0|0|0|0|0|")]
        [InlineData("Sun|0|0|0|0|x|stock")]
        [InlineData("Sun|0|0|0|0|NaN|stock")]
        [InlineData("Sun|0|0|0|0|0|stock|1")]
        public void ALineThatIsNone_IsRefused(string line)
        {
            Assert.False(RacePlanetPlace.TryRead(line.Split('|'), out _));
        }
    }

    public class PlanetGroundTests
    {
        private static string GroundOf(string body)
        {
            string ground;
            return PlanetGround.Read(Root("name = X; " + body)).TryGetValue("X", out ground) ? ground : null;
        }

        private static ConfigNode Root(string body)
        {
            var root = new ConfigNode("Kopernicus");
            root.AddNode("Body", SyntheticRaceContent.Cfg(body));
            return root;
        }

        private const string Own = "Template { name = X } ", Heights = "PQS { Mods { VertexHeightMap { map = A/heights.dds; deformity = 7500 } } }";

        [Fact]
        public void WithoutKopernicus_EveryGroundIsKsps()
        {
            Assert.Empty(PlanetGround.Read(null));
            Assert.Empty(PlanetGround.Read(new ConfigNode("Kopernicus")));
        }

        /// <summary>What a pack like a visual one does: Kopernicus' own config names all of KSP's planets too.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("Orbit { semiMajorAxis = 5 }")]
        [InlineData("PQS { Material { steepPower = 1 } }")]
        [InlineData("PQS { Mods { VertexColorMap { map = A/c.dds } HeightColorMap { blend = 1 } AltitudeAlpha { atmosphereDepth = 4 } } }")]
        [InlineData("PQS { Mods { LandControl { altitudeBlend = 0.1; LandClasses { Class { name = a; alterRealHeight = 0; minimumRealHeight = 0.0 } } } } }")]
        public void Looks_LeaveTheGround(string changed)
        {
            Assert.Null(GroundOf(Own + changed));
        }

        [Fact]
        public void WhateverMovesTheGround_IsAnotherGround()
        {
            string[] grounds = new[]
            {
                Own + Heights,
                Own + Heights.Replace("7500", "7501"),
                Own + Heights.Replace("heights", "other"),
                Own + "PQS { Mods { VertexHeightMap { deformity = 7500; map = A/heights.dds } VertexNoise { seed = 4 } } }",
                "Template { name = Mun } ",
                "Template { name = Mun } " + Heights,
                "Template { name = X; removePQSMods = VertexSimplexHeight, VertexColorMap }",
                "Template { name = X; removeAllPQSMods = true }",
                Own + "PQS { Mods { LandControl { LandClasses { Class { name = a; alterRealHeight = 20 } } } } }",
            }.Select(GroundOf).ToArray();
            Assert.All(grounds, g => Assert.Matches("^[0-9a-f]{16}$", g));
            Assert.Equal(grounds.Length, grounds.Distinct().Count());
        }

        [Fact]
        public void AnotherSpellingAndOtherColours_AreTheSameGround()
        {
            Assert.Equal(GroundOf(Own + Heights), GroundOf(Own
                + "PQS { Mods { VertexHeightMap { map = A/heights.dds; deformity = 7500.0 } VertexColorSolid { color = 1,1,1 } } }"));
        }

        [Fact]
        public void AnAddedPlanet_IsKnownByTheNameItHasInTheGame()
        {
            Dictionary<string, string> grounds = PlanetGround.Read(Root("name = Kerbin2; cbNameLater = Tekto; Template { name = Laythe }"));
            Assert.Equal("Tekto", grounds.Keys.Single());
        }
    }
}
