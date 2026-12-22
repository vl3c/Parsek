using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The flag surfaces a part's ghost paints (todo GHOST-FLAG-DECAL-BLACK): the pure
    /// transcription of stock FlagDecal / FlagDecalBackground flight-start behaviour.
    /// </summary>
    public class GhostFlagDecalPlanTests
    {
        private static ConfigNode Module(ConfigNode parent, string name, params string[] kv)
        {
            ConfigNode m = parent.AddNode("MODULE");
            m.AddValue("name", name);
            for (int i = 0; i + 1 < kv.Length; i += 2)
                m.AddValue(kv[i], kv[i + 1]);
            return m;
        }

        private static ConfigNode Mesh(ConfigNode module, string name, string displayName, string meshName)
        {
            ConfigNode mesh = module.AddNode("MESH");
            if (name != null) mesh.AddValue("name", name);
            if (displayName != null) mesh.AddValue("displayName", displayName);
            if (meshName != null) mesh.AddValue("meshName", meshName);
            return mesh;
        }

        [Fact]
        public void FlagDecal_TakesThePartFlagAndThePersistedState()
        {
            var config = new ConfigNode("PART");
            Module(config, "FlagDecal", "textureQuadName", "flagTransform");
            var part = new ConfigNode("PART");
            part.AddValue("flag", "Squad/Flags/kerbin");
            Module(part, "FlagDecal", "flagDisplayed", "True", "isMirrored", "True");

            List<FlagDecalGhostPlan> plans = GhostVisualBuilder.ResolveFlagDecalPlans(config, part);

            Assert.Single(plans);
            Assert.Equal("FlagDecal", plans[0].moduleName);
            Assert.Equal(new[] { "flagTransform" }, plans[0].transformNames.ToArray());
            Assert.Equal("Squad/Flags/kerbin", plans[0].flagUrl);
            Assert.True(plans[0].mirrored);
            Assert.True(plans[0].displayed);
            Assert.False(plans[0].background);
        }

        [Fact]
        public void FlagDecal_HiddenFlag_IsNotDisplayed()
        {
            var config = new ConfigNode("PART");
            Module(config, "FlagDecal", "textureQuadName", "flagTransform");
            var part = new ConfigNode("PART");
            part.AddValue("flag", "Squad/Flags/default");
            Module(part, "FlagDecal", "flagDisplayed", "False", "isMirrored", "False");

            FlagDecalGhostPlan plan = GhostVisualBuilder.ResolveFlagDecalPlans(config, part)[0];

            Assert.False(plan.displayed);
            Assert.False(plan.mirrored);
        }

        [Fact]
        public void FlagDecal_SnapshotWithoutModule_UsesStockDefaults()
        {
            var config = new ConfigNode("PART");
            Module(config, "FlagDecal", "textureQuadName", "flagTransform");
            var part = new ConfigNode("PART");

            FlagDecalGhostPlan plan = GhostVisualBuilder.ResolveFlagDecalPlans(config, part)[0];

            Assert.True(plan.displayed);
            Assert.False(plan.mirrored);
            Assert.Equal(string.Empty, plan.flagUrl);
        }

        [Fact]
        public void FlagDecal_EmptyQuadName_PaintsNothing()
        {
            var config = new ConfigNode("PART");
            Module(config, "FlagDecal");
            var part = new ConfigNode("PART");
            part.AddValue("flag", "Squad/Flags/default");

            Assert.Empty(GhostVisualBuilder.ResolveFlagDecalPlans(config, part));
        }

        [Fact]
        public void FlagDecal_TwoModules_PairWithSnapshotModulesInOrder()
        {
            var config = new ConfigNode("PART");
            Module(config, "FlagDecal", "textureQuadName", "flagA");
            Module(config, "ModuleCommand");
            Module(config, "FlagDecal", "textureQuadName", "flagB");
            var part = new ConfigNode("PART");
            part.AddValue("flag", "Squad/Flags/default");
            Module(part, "FlagDecal", "isMirrored", "False");
            Module(part, "ModuleCommand");
            Module(part, "FlagDecal", "isMirrored", "True");

            List<FlagDecalGhostPlan> plans = GhostVisualBuilder.ResolveFlagDecalPlans(config, part);

            Assert.Equal(2, plans.Count);
            Assert.Equal("flagA", plans[0].transformNames[0]);
            Assert.False(plans[0].mirrored);
            Assert.Equal("flagB", plans[1].transformNames[0]);
            Assert.True(plans[1].mirrored);
        }

        [Fact]
        public void FlagDecalBackground_TakesItsOwnFlagUrl_NotThePartFlag()
        {
            var config = new ConfigNode("PART");
            ConfigNode module = Module(config, "FlagDecalBackground", "textureQuadName", "ignored");
            Mesh(module, "Size0", "#small", "Flag_0");
            Mesh(module, "Size0", "#small", "Flag_0");
            Mesh(module, "Size1", "#large", "Flag_1");
            Mesh(module, "NoMesh", "#x", null);
            var part = new ConfigNode("PART");
            part.AddValue("flag", "Squad/Flags/default");
            Module(part, "FlagDecalBackground", "currentflagUrl", "Squad/Flags/minmus", "isMirrored", "True");

            List<FlagDecalGhostPlan> plans = GhostVisualBuilder.ResolveFlagDecalPlans(config, part);

            Assert.Single(plans);
            Assert.True(plans[0].background);
            Assert.Equal("Squad/Flags/minmus", plans[0].flagUrl);
            Assert.True(plans[0].mirrored);
            Assert.True(plans[0].displayed);
            Assert.Equal(new[] { "Flag_0", "Flag_1" }, plans[0].transformNames.ToArray());
        }

        [Fact]
        public void NoFlagModule_NoPlans()
        {
            var config = new ConfigNode("PART");
            Module(config, "ModuleCommand");
            Assert.Empty(GhostVisualBuilder.ResolveFlagDecalPlans(config, new ConfigNode("PART")));
            Assert.Empty(GhostVisualBuilder.ResolveFlagDecalPlans(null, null));
        }

        [Theory]
        [InlineData(true, 1f, true)]
        [InlineData(true, -1f, false)]
        [InlineData(false, -1f, true)]
        [InlineData(false, 1f, false)]
        public void FlipRule_MatchesStockFlipTexture(bool mirrored, float scaleX, bool flip)
        {
            Assert.Equal(flip, GhostVisualBuilder.ShouldFlipFlagTextureScale(mirrored, scaleX));
        }
    }
}
