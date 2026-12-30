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

        // Universal Storage 2's advanced micro satellite: three engines, of which the mod runs the chosen one.
        [Fact]
        public void EngineSwitch_IsAuthoredWithTheCasesEngine_AndItsNozzleAndTank()
        {
            string[] names = { "ModuleEnginesFX", "USMeshSwitch", "USSwitchControl", "USMeshSwitch", "USFuelSwitch", "USEngineSwitch" };
            string[] ids = { null, "1", "0", "0", "0", "0" };
            ConfigNode config = Part(), saved = Part();
            for (int i = 0; i < names.Length; i++)
            {
                config.AddNode(ids[i] == null ? Module(names[i]) : Module(names[i], "SwitchID", ids[i]));
                saved.AddNode(Module(names[i]));
            }
            Assert.True(PartParityFxEngineCharge.AuthorEngineChoice(config, saved, 2));
            ConfigNode[] m = saved.GetNodes("MODULE");
            Assert.Null(m[1].GetValue("CurrentSelection"));
            Assert.Equal("2", m[2].GetValue("CurrentSelection"));
            Assert.Equal("2", m[3].GetValue("CurrentSelection"));
            Assert.Equal("2/0", m[4].GetValue("selectedTankModeOne") + "/" + m[4].GetValue("selectedTankModeTwo"));
            Assert.Equal("2", m[5].GetValue("selectedEngine"));
        }

        // KIU Pack's Zhuque-3 cluster: the mod runs the engine of the saved mode and shuts the others down.
        [Fact]
        public void ClusterMode_IsTheCasesEngine()
        {
            ConfigNode config = Part(Module(EngineModeClusterPlan.ModuleName));
            ConfigNode saved = Part(Module(EngineModeClusterPlan.ModuleName, "currentMode", "9"));
            Assert.True(PartParityFxEngineCharge.AuthorClusterMode(config, saved, "TQ12A_V3_Stock_Mode3"));
            Assert.Equal("3", saved.GetNode("MODULE").GetValue("currentMode"));
            Assert.False(PartParityFxEngineCharge.AuthorClusterMode(config, saved, "other"));
            Assert.False(PartParityFxEngineCharge.AuthorClusterMode(config, saved, null));
            Assert.False(PartParityFxEngineCharge.AuthorClusterMode(Part(), saved, "TQ12A_V3_Stock_Mode5"));
            Assert.Equal("3", saved.GetNode("MODULE").GetValue("currentMode"));
        }

        [Fact]
        public void EngineChoice_IsNotAuthoredWithoutTheSwitch()
        {
            ConfigNode saved = Part(Module("ModuleEnginesFX"), Module("USMeshSwitch"));
            Assert.False(PartParityFxEngineCharge.AuthorEngineChoice(
                Part(Module("ModuleEnginesFX"), Module("USMeshSwitch", "SwitchID", "0")), saved, 0));
            Assert.All(saved.GetNodes("MODULE"), x => Assert.Equal(1, x.CountValues));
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
            Assert.Null(PartParityFxEngineCharge.PulseCharge(part));
            Assert.Null(PartParityFxEngineCharge.PulseCharge(null));
        }

        [Theory]
        [InlineData("NPU-250;NPU-500", "NPU-250")]
        [InlineData(" NPU-1000 ", "NPU-1000")]
        [InlineData("", null)]
        public void APulseEngine_CarriesTheFirstChargeOfItsList(string list, string expected)
            => Assert.Equal(expected, PartParityFxEngineCharge.PulseCharge(Part(Module("ModuleEnginesFX"),
                Module("USI_PulseDrive", "fuelList", list))));
    }
}
