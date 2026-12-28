using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Tiled heat shields on ghosts: which saved parts the tiles are worked out from, when a
    /// finished set fits another ghost, and how the glow runs.</summary>
    public class GhostTilePlanTests
    {
        private static ConfigNode Part(string name, int parent, bool onSurface = false, string shieldPattern = null,
            params string[] attached)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", name);
            part.AddValue("parent", parent.ToString());
            part.AddValue("position", "0,1,0");
            part.AddValue("rotation", "0,0,0,1");
            part.AddValue("attm", onSurface ? "1" : "0");
            foreach (string node in attached) part.AddValue("attN", node);
            if (shieldPattern == null) return part;
            ConfigNode shield = part.AddNode("MODULE");
            shield.AddValue("name", GhostTilePlan.ShieldModuleName);
            shield.AddValue("pattern", shieldPattern);
            ConfigNode finish = part.AddNode("MODULE");
            finish.AddValue("name", GhostTilePlan.FinishModuleName);
            finish.AddValue("finish", "Black");
            return part;
        }

        private static GhostTileLink[] Links(params ConfigNode[] parts)
            => parts.Select((p, i) => GhostTilePlan.ReadLink(p, i, parts.Length)).ToArray();

        private static string Needed(GhostTileLink[] links, int root = 0)
        {
            bool[] needed = GhostTilePlan.PartsNeeded(links, root);
            return needed == null ? null : string.Join(",", Enumerable.Range(0, links.Length).Where(i => needed[i]));
        }

        [Fact]
        public void ASavedPart_SaysWhatItHangsOn()
        {
            GhostTileLink link = GhostTilePlan.ReadLink(Part("tank", 0, false, null, "top, 0", "bottom, 2_0|1|0",
                "side,-1", "back, 1", "front, 2, Null"), 1, 3);
            Assert.Equal(0, link.Parent);
            Assert.False(link.OnSurface);
            Assert.False(link.IsShield);
            // One that is no plain part number, one that is free and one that names itself are no joints.
            Assert.Equal(new[] { "top>0", "front>2" }, link.Nodes.Select((KeyValuePair<string, int> n) => n.Key + ">" + n.Value));

            GhostTileLink shield = GhostTilePlan.ReadLink(Part("tiles", 1, true, "Hex"), 2, 3);
            Assert.True(shield.OnSurface);
            Assert.True(shield.IsShield);
            Assert.Equal(1, shield.Parent);
            // A root part names itself.
            Assert.Equal(-1, GhostTilePlan.ReadLink(Part("root", 0), 0, 3).Parent);
        }

        [Fact]
        public void TheRoot_IsTheOneTheShipNames_ElseThePartThatHangsOnNothing()
        {
            GhostTileLink[] links = Links(Part("a", 1), Part("b", 1), Part("c", 1));
            var ship = new ConfigNode("VESSEL");
            Assert.Equal(1, GhostTilePlan.RootIndex(ship, links));
            ship.AddValue("root", "2");
            Assert.Equal(2, GhostTilePlan.RootIndex(ship, links));
            ship.SetValue("root", "9");
            Assert.Equal(1, GhostTilePlan.RootIndex(ship, links));
        }

        // catches: copying a whole station for one tiled capsule, or missing the wing beside a tiled wing.
        [Fact]
        public void TheTilesAskFor_TheHullAndItsNeighbours_AndTheRoot()
        {
            // 0 - 1 - 2 - 3 - 4 - 5 - 6 in a row, the shield (7) on part 4.
            ConfigNode[] row = Enumerable.Range(0, 7).Select(i => Part("tank", i == 0 ? 0 : i - 1))
                .Concat(new[] { Part("tiles", 4, true, "Hex") }).ToArray();
            Assert.Equal("0,2,3,4,5,6,7", Needed(Links(row)));
        }

        [Fact]
        public void AShipWithoutTiles_OrWithTilesOnNothing_AsksForNothing()
        {
            Assert.Null(Needed(Links(Part("a", 0), Part("b", 0))));
            Assert.Null(Needed(Links(Part("tiles", 0, false, "Hex"), Part("b", 0))));
            Assert.Null(Needed(new GhostTileLink[0]));
        }

        // The mod keeps the area of the older shield (lower id) free of a younger one's tiles.
        [Fact]
        public void AYoungerShield_WaitsForAnOlderOneOnTheSameHull()
        {
            Assert.True(GhostTilePlan.WaitsFor(3, 20, 3, 10));
            Assert.False(GhostTilePlan.WaitsFor(3, 10, 3, 20));
            Assert.False(GhostTilePlan.WaitsFor(3, 20, 4, 10));
            Assert.False(GhostTilePlan.WaitsFor(3, 10, 3, 10));
        }

        [Fact]
        public void TheKey_ChangesWithWhatShapesTheTiles_AndNotWithTheBookkeeping()
        {
            ulong Key(ConfigNode part) => GhostTilePlan.HashPart(GhostTilePlan.HashStart, part);
            ConfigNode Shield() => Part("tiles", 1, true, "Hex");
            ConfigNode With(System.Action<ConfigNode> change)
            {
                ConfigNode p = Shield();
                change(p);
                return p;
            }
            ulong plain = Key(Shield());
            Assert.Equal(plain, Key(Shield()));
            Assert.Equal(plain, Key(With(p => p.AddValue("uid", "77"))));
            Assert.Equal(plain, Key(With(p => p.AddNode("MODULE").AddValue("name", "ModuleB9PartSwitch"))));
            Assert.NotEqual(plain, Key(With(p => p.GetNodes("MODULE")[0].SetValue("pattern", "Square"))));
            Assert.NotEqual(plain, Key(With(p => p.GetNodes("MODULE")[1].SetValue("finish", "Steel"))));
            Assert.NotEqual(plain, Key(With(p => p.SetValue("position", "0,2,0"))));
            Assert.NotEqual(plain, Key(With(p => p.AddNode("RESOURCE").AddValue("amount", "3"))));
        }

        [Fact]
        public void TilesGlowWithTheHeat_AndCoolAfterIt()
        {
            Assert.Equal(GhostTilePlan.ColdKelvin, GhostTilePlan.TargetKelvin(0f));
            Assert.True(GhostTilePlan.TargetKelvin(0.1f) > GhostTilePlan.FirstHeatKelvin);
            Assert.Equal(GhostTilePlan.FullHeatKelvin, GhostTilePlan.TargetKelvin(1f));

            float hot = GhostTilePlan.ColdKelvin;
            for (int i = 0; i < 100; i++) hot = GhostTilePlan.StepKelvin(hot, GhostTilePlan.FullHeatKelvin, 0.1f);
            Assert.InRange(hot, 1200f, GhostTilePlan.FullHeatKelvin);
            Assert.Equal(GhostTilePlan.GlowSteps - 1, GhostTilePlan.StepOf(hot));
            // One long step comes out where many short ones do: warp makes no other glow.
            Assert.Equal((double)GhostTilePlan.StepKelvin(GhostTilePlan.ColdKelvin, GhostTilePlan.FullHeatKelvin, 10f), hot, 1);

            float cold = GhostTilePlan.StepKelvin(hot, GhostTilePlan.ColdKelvin, 60f);
            Assert.True(cold < GhostTilePlan.ColdKelvin + 1f);
            Assert.Equal(0, GhostTilePlan.StepOf(cold));
        }

        [Fact]
        public void EveryGlowStep_HasItsOwnTemperature()
        {
            for (int i = 0; i < GhostTilePlan.GlowSteps; i++)
                Assert.Equal(i, GhostTilePlan.StepOf(GhostTilePlan.KelvinOfStep(i)));
            Assert.Equal(GhostTilePlan.GlowSteps - 1, GhostTilePlan.StepOf(5000f));
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0.3f, 1f)]
        [InlineData(0.1f, 0.5f)]
        [InlineData(-0.1f, 0f)]
        [InlineData(-1f, 0f)]
        public void TilesGlowOnTheSideTheyFlyInto(float cosine, float expected)
            => Assert.Equal((double)expected, GhostTilePlan.FacingShare(cosine), 4);

        // catches: the reentry glow or fire taking tiles for hull and swapping their materials.
        [Fact]
        public void TilesAreNoHull()
            => Assert.True(GhostNotHull.IsExtraObjectName(GhostNotHull.TileObjectName));
    }
}
