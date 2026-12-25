using System.Collections.Generic;
using System.Globalization;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The prepared state of the engines that will not light bare (Far Future Technologies):
    /// a full capacitor, or a running reactor with its fuel aboard.</summary>
    public class PartParityFxEngineChargeTests
    {
        private static ConfigNode Module(string name, params string[] values)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", name);
            for (int i = 0; i + 1 < values.Length; i += 2) m.AddValue(values[i], values[i + 1]);
            return m;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        private static ConfigNode Reactor(params string[][] modes)
        {
            ConfigNode m = Module(PartParityFxEngineCharge.FusionEngine, "Enabled", "False");
            foreach (string[] fuels in modes)
            {
                ConfigNode mode = m.AddNode("FUSIONMODE");
                foreach (string fuel in fuels) mode.AddNode("INPUT_RESOURCE").AddValue("ResourceName", fuel);
            }
            return m;
        }

        [Fact]
        public void ChargeableEngine_IsAuthoredFull_AndNotCutAtLowThrottle()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                ConfigNode part = Part(Module("ModuleEnginesFX"),
                    Module(PartParityFxEngineCharge.ChargeableEngine, "ChargeGoal", "2000.5"));
                ConfigNode saved1 = Module(PartParityFxEngineCharge.ChargeableEngine);
                Assert.True(PartParityFxEngineCharge.AuthorModule(part, PartParityFxEngineCharge.ChargeableEngine, saved1));
                Assert.Equal("True", saved1.GetValue("Charged"));
                Assert.Equal("2000.5", saved1.GetValue("CurrentCharge"));
                Assert.Equal("False", saved1.GetValue("ShutdownEngineOnLowThrottle"));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FusionEngine_IsAuthoredRunning_WithEachFuelOnce()
        {
            ConfigNode part = Part(Reactor(new[] { "LqdDeuterium", "LqdHe3" }, new[] { "LqdDeuterium" }));
            ConfigNode node = Module(PartParityFxEngineCharge.FusionEngine);
            Assert.True(PartParityFxEngineCharge.AuthorModule(part, PartParityFxEngineCharge.FusionEngine, node));
            Assert.Equal("True", node.GetValue("Enabled"));
            Assert.Equal(PartParityFxEngineCharge.NoHeatLimit, node.GetValue("ShutdownTemperature"));
            Assert.Equal(new List<string> { "LqdDeuterium", "LqdHe3" }, PartParityFxEngineCharge.ReactorFuels(part));
        }

        [Fact]
        public void HeatLimit_IsLiftedOnlyOnAPartThatNeedsPreparing()
        {
            ConfigNode node = Module(PartParityFxEngineCharge.HeatEngine);
            Assert.False(PartParityFxEngineCharge.AuthorModule(
                Part(Module("ModuleEnginesFX"), Module(PartParityFxEngineCharge.HeatEngine)), PartParityFxEngineCharge.HeatEngine, node));
            Assert.False(node.HasValue("shutdownTemperature"));

            Assert.True(PartParityFxEngineCharge.AuthorModule(
                Part(Module(PartParityFxEngineCharge.ChargeableEngine)), PartParityFxEngineCharge.HeatEngine, node));
            Assert.Equal(PartParityFxEngineCharge.NoHeatLimit, node.GetValue("shutdownTemperature"));
        }

        [Fact]
        public void OtherParts_AreLeftAlone()
        {
            ConfigNode part = Part(Module("ModuleEnginesFX"));
            ConfigNode node = Module("ModuleEnginesFX");
            Assert.False(PartParityFxEngineCharge.Applies(part));
            Assert.False(PartParityFxEngineCharge.Applies(null));
            Assert.False(PartParityFxEngineCharge.AuthorModule(part, "ModuleEnginesFX", node));
            Assert.Equal(1, node.CountValues);
            Assert.Empty(PartParityFxEngineCharge.ReactorFuels(part));
            Assert.Empty(PartParityFxEngineCharge.ReactorFuels(null));
        }
    }
}
