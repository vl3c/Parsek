using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The fuel and waste lamps of Near Future Electrical's nuclear fuel containers.</summary>
    public class GhostResourceLampTests
    {
        private static ConfigNode Module(ConfigNode part, string name, params string[] pairs)
        {
            ConfigNode node = part.AddNode("MODULE");
            node.AddValue("name", name);
            for (int i = 0; i < pairs.Length; i += 2) node.AddValue(pairs[i], pairs[i + 1]);
            return node;
        }

        private static ConfigNode Resource(string name, string amount, string max)
        {
            var part = new ConfigNode("PART");
            ConfigNode node = part.AddNode("RESOURCE");
            node.AddValue("name", name);
            if (amount != null) node.AddValue("amount", amount);
            if (max != null) node.AddValue("maxAmount", max);
            return part;
        }

        [Fact]
        public void SystemHeatContainer_EachAnimatorColoursTheModuleItNames()
        {
            var part = new ConfigNode("PART");
            Module(part, "ModuleSystemHeatResourceAnimator", "ResourceName", "EnrichedUranium", "ScalarModuleID", "fuelColor");
            Module(part, "ModuleSystemHeatResourceAnimator", "ResourceName", "DepletedFuel", "ScalarModuleID", "wasteColor");
            Module(part, "ModuleSystemHeatColorAnimator", "moduleID", "wasteColor",
                "includedTransformList", "WasteLights,WasteLightsGlow", "shaderProperty", "_TintColor");
            Module(part, "ModuleSystemHeatColorAnimator", "moduleID", "fuelColor",
                "includedTransformList", "FuelLights,FuelLightsGlow", "shaderProperty", "_TintColor");

            List<ResourceLamp> lamps = GhostVisualBuilder.FindResourceLamps(part);

            Assert.Equal(2, lamps.Count);
            Assert.Equal("EnrichedUranium", lamps[0].resource);
            Assert.Equal(new[] { "FuelLights", "FuelLightsGlow" }, lamps[0].rendererNames);
            Assert.Equal("DepletedFuel", lamps[1].resource);
            Assert.Equal(new[] { "WasteLights", "WasteLightsGlow" }, lamps[1].rendererNames);
            Assert.Equal("_TintColor", lamps[1].shaderProperty);
            Assert.Equal(1f, lamps[1].colorScale);
        }

        [Fact]
        public void OlderContainer_DrivesTwoColorChangers()
        {
            var part = new ConfigNode("PART");
            Module(part, "RadioactiveStorageContainer", "wasteModuleID", "wasteColor", "fuelModuleID", "fuelColor");
            ConfigNode waste = Module(part, "ModuleColorChanger", "moduleID", "wasteColor", "shaderProperty", "_TintColor",
                "includedRenderer", "WasteLights", "includedRenderer", "WasteLightsGlow");
            Module(part, "ModuleColorChanger", "moduleID", "fuelColor", "shaderProperty", "_TintColor",
                "includedRenderer", "FuelLights");

            List<ResourceLamp> lamps = GhostVisualBuilder.FindResourceLamps(part);

            Assert.Equal(2, lamps.Count);
            Assert.Equal("EnrichedUranium", lamps[0].resource);
            Assert.Equal(new[] { "FuelLights" }, lamps[0].rendererNames);
            Assert.Equal("DepletedFuel", lamps[1].resource);
            Assert.Same(waste, lamps[1].colorModule);
        }

        [Fact]
        public void NoLamp_ForOtherParts_AndForAModuleThatIsNotThereOrNamesNoRenderer()
        {
            Assert.Null(GhostVisualBuilder.FindResourceLamps(null));
            var part = new ConfigNode("PART");
            Module(part, "ModuleColorChanger", "moduleID", "cabin", "shaderProperty", "_EmissiveColor");
            Assert.Null(GhostVisualBuilder.FindResourceLamps(part));
            Module(part, "ModuleSystemHeatResourceAnimator", "ResourceName", "DepletedFuel", "ScalarModuleID", "gone");
            Assert.Null(GhostVisualBuilder.FindResourceLamps(part));
            Module(part, "ModuleSystemHeatColorAnimator", "moduleID", "gone", "shaderProperty", "_TintColor");
            Assert.Null(GhostVisualBuilder.FindResourceLamps(part));
        }

        [Theory]
        [InlineData("60", "60", 1f)]
        [InlineData("15", "60", 0.25f)]
        [InlineData("0", "60", 0f)]
        [InlineData("5", "0", 0f)]
        [InlineData("70", "60", 1f)]
        [InlineData(null, "60", 0f)]
        public void Fill_IsAmountOverMax(string amount, string max, float expected)
            => Assert.Equal(expected, GhostVisualBuilder.ResourceFill(Resource("DepletedFuel", amount, max), "DepletedFuel"));

        [Fact]
        public void Fill_IsZeroWithoutTheResource()
        {
            Assert.Equal(0f, GhostVisualBuilder.ResourceFill(Resource("LiquidFuel", "5", "5"), "DepletedFuel"));
            Assert.Equal(0f, GhostVisualBuilder.ResourceFill(null, "DepletedFuel"));
        }
    }
}
