using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The IndicatorLights mod's lamps on ghosts (todo GHOST-INDICATORLIGHTS-LED-NOT-MODELLED).</summary>
    public class GhostIndicatorLampTests
    {
        private static readonly Color Off = Color.black;

        private static ConfigNode Module(ConfigNode part, string name, params string[] pairs)
        {
            ConfigNode node = part.AddNode("MODULE");
            node.AddValue("name", name);
            for (int i = 0; i < pairs.Length; i += 2) node.AddValue(pairs[i], pairs[i + 1]);
            return node;
        }

        // A part with one lamp and the controller that writes it.
        private static ConfigNode Lamp(string controller, params string[] pairs)
        {
            var part = new ConfigNode("PART");
            Module(part, IndicatorLampColors.EmissiveModule, "target", "IndicatorLights/Meshes/lamp", "emissiveName", "led");
            Module(part, controller, pairs).AddValue("emissiveName", "led");
            return part;
        }

        private static ConfigNode Snapshot(string resource = null, string amount = null, string flowState = null)
        {
            var part = new ConfigNode("PART");
            if (resource == null) return part;
            ConfigNode node = part.AddNode("RESOURCE");
            node.AddValue("name", resource);
            node.AddValue("amount", amount);
            node.AddValue("maxAmount", "100");
            if (flowState != null) node.AddValue("flowState", flowState);
            return part;
        }

        private static Color ColorOf(ConfigNode config, ConfigNode saved, Func<string, string> trait = null)
        {
            List<IndicatorLamp> lamps = IndicatorLampColors.Read(config, saved, trait);
            Assert.Single(lamps);
            return lamps[0].color;
        }

        private static void Same(Color expected, Color actual)
        {
            Assert.Equal((double)expected.r, actual.r, 3);
            Assert.Equal((double)expected.g, actual.g, 3);
            Assert.Equal((double)expected.b, actual.b, 3);
            Assert.Equal((double)1f, actual.a, 3);
        }

        private static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

        [Fact]
        public void PartWithoutLamps_IsLeftAlone()
        {
            var part = new ConfigNode("PART");
            Module(part, "ModuleCommand");
            Assert.Null(IndicatorLampColors.Read(part, Snapshot(), null));
            Assert.Null(IndicatorLampColors.Read(null, null, null));
        }

        // The green placeholder of the lamp model must never stay: what is unknown is dark.
        [Theory]
        [InlineData("ModuleDataTransmitterIndicator")]
        [InlineData("ModuleConverterIndicator")]
        [InlineData("ModuleSomethingNewer")]
        public void ADishAtRest_OrAnUnknownController_IsDark(string controller)
        {
            Same(Off, ColorOf(Lamp(controller, "busyColor", "random($ToggleLED, $Off, 3)"), Snapshot()));
        }

        [Fact]
        public void ALampNoControllerNames_IsDark()
        {
            var part = new ConfigNode("PART");
            Module(part, IndicatorLampColors.EmissiveModule, "target", "lamp", "renderType", "tint");
            List<IndicatorLamp> lamps = IndicatorLampColors.Read(part, null, null);
            Same(Off, lamps[0].color);
            Assert.Equal("_TintColor", lamps[0].shaderProperty);
        }

        [Theory]
        [InlineData("100", 0f, 1f, 0f)]
        [InlineData("50", 0.7f, 0.644f, 0.011f)]
        [InlineData("20", 0.5f, 0f, 0f)]
        [InlineData("1", 0.4f, 0f, 0f)]
        [InlineData("0", 0f, 0f, 0f)]
        public void ABattery_ShowsItsCharge(string amount, float r, float g, float b)
        {
            Same(C(r, g, b), ColorOf(Lamp("ModuleResourceLevelIndicator"), Snapshot("ElectricCharge", amount)));
        }

        // Blinking on the level colour while its flow is off: on for the longer part.
        [Fact]
        public void ABatterySwitchedOff_KeepsTheLongerColourOfItsBlink()
        {
            ConfigNode part = Lamp("ModuleResourceEnabledIndicator",
                "enabledColor", "ModuleResourceLevelIndicator",
                "disabledColor", "blink(ModuleResourceLevelIndicator, 900, $Off, 300)");
            Module(part, "ModuleResourceLevelIndicator");
            Same(C(0f, 1f, 0f), ColorOf(part, Snapshot("ElectricCharge", "90", "True")));
            Same(C(0f, 1f, 0f), ColorOf(part, Snapshot("ElectricCharge", "90", "False")));
            part.GetNodes("MODULE")[1].SetValue("disabledColor", "blink($ToggleLED, 120, $Off, 1080)");
            Same(Off, ColorOf(part, Snapshot("ElectricCharge", "90", "False")));
        }

        [Theory]
        [InlineData("#ff8000", 1f, 0.502f, 0f)]
        [InlineData("#ff800040", 1f, 0.502f, 0f)]
        [InlineData("dim(#ffffff, 0.25)", 0.25f, 0.25f, 0.25f)]
        [InlineData("pulsate($Warning, 1000, 0.2, 0.6)", 0.4f, 0f, 0f)]
        [InlineData("blink(dim($Warning, 0.5), 900, $Off, 100)", 0.5f, 0f, 0f)]
        [InlineData("random($ToggleLED, $Off, 3)", 0f, 0f, 0f)]
        [InlineData("$NoSuchColor", 0f, 0f, 0f)]
        [InlineData("#zzz", 0f, 0f, 0f)]
        public void ColorSources(string id, float r, float g, float b)
        {
            Same(C(r, g, b), ColorOf(Lamp("ModuleDataTransmitterIndicator", "inactiveColor", id), Snapshot()));
        }

        [Fact]
        public void ControllersThatNameEachOther_EndDark()
        {
            ConfigNode part = Lamp("ModuleDataTransmitterIndicator", "inactiveColor", "other");
            Module(part, "ModuleScienceAvailabilityIndicator", "controllerName", "other",
                "lowValueColor", "ModuleDataTransmitterIndicator");
            Same(Off, ColorOf(part, Snapshot()));
        }

        [Fact]
        public void ACabin_ShowsWhoSitsInEachSeat()
        {
            var part = new ConfigNode("PART");
            for (int i = 0; i < 4; i++)
            {
                Module(part, IndicatorLampColors.EmissiveModule, "target", "lamp:" + i, "emissiveName", "seat" + i);
                Module(part, "ModuleCrewIndicator", "emissiveName", "seat" + i, "toggleName", "crew");
            }
            Module(part, "ModuleCrewIndicatorToggle", "toggleName", "crew");
            ConfigNode saved = Snapshot();
            saved.AddValue("crew", "Made Up Pilot");
            saved.AddValue("crew", "Made Up Scientist");
            saved.AddValue("crew", "Nobody Now");
            string Trait(string name) => name.Contains("Pilot") ? "Pilot" : name.Contains("Scientist") ? "Scientist" : null;

            List<IndicatorLamp> lamps = IndicatorLampColors.Read(part, saved, Trait);
            Same(C(0.5f, 0.32f, 0.05f), lamps[0].color);
            Same(C(0.05f, 0.05f, 0.95f), lamps[1].color);
            Same(Off, lamps[2].color);
            Same(Off, lamps[3].color);

            Module(saved, "ModuleCrewIndicatorToggle", "status", "False");
            Same(Off, IndicatorLampColors.Read(part, saved, Trait)[0].color);
        }

        // Each experiment lamp follows its own experiment of the part.
        [Fact]
        public void AnExperiment_IsLitWhenItHoldsData()
        {
            var part = new ConfigNode("PART");
            foreach (string id in new[] { "one", "two" })
            {
                Module(part, IndicatorLampColors.EmissiveModule, "target", "lamp", "emissiveName", id);
                Module(part, "ModuleScienceExperiment", "experimentID", id);
                Module(part, "ModuleScienceDataIndicator", "emissiveName", id, "experimentID", id, "dataColor", "$HighScience");
            }
            ConfigNode saved = Snapshot();
            Module(saved, "ModuleScienceExperiment");
            Module(saved, "ModuleScienceExperiment").AddNode("ScienceData");
            List<IndicatorLamp> lamps = IndicatorLampColors.Read(part, saved, null);
            Same(Off, lamps[0].color);
            Same(C(0f, 0.85f, 0.15f), lamps[1].color);
        }

        [Theory]
        [InlineData("Active", "0", 0f, 0.5f, 0f)]
        [InlineData("Active", "2", 0f, 0f, 0.5f)]
        [InlineData("Disabled", "0", 0f, 0f, 0f)]
        [InlineData("Broken", "0", 0.5f, 0f, 0f)]
        public void AReactionWheel_ShowsItsState(string state, string mode, float r, float g, float b)
        {
            ConfigNode part = Lamp("ModuleReactionWheelIndicator");
            Module(part, "ModuleReactionWheel");
            ConfigNode saved = Snapshot();
            Module(saved, "ModuleReactionWheel", "WheelState", state, "actuatorModeCycle", mode);
            Same(C(r, g, b), ColorOf(part, saved));
        }

        [Theory]
        [InlineData("Ready", "True", 0f, 0.7f, 0f)]
        [InlineData("Ready", "False", 0.6f, 0f, 0f)]
        [InlineData("Disengage", "True", 0f, 0f, 0f)]
        public void ADockingPort_ShowsItsCrossfeed(string state, string crossfeed, float r, float g, float b)
        {
            ConfigNode part = Lamp("ModuleDockingStateIndicator",
                "readyColor", "ModuleDockingCrossfeedIndicator",
                "disengageColor", "blink(ModuleDockingCrossfeedIndicator, 120, $Off, 1080)");
            Module(part, "ModuleDockingCrossfeedIndicator");
            Module(part, "ModuleDockingNode");
            ConfigNode saved = Snapshot();
            Module(saved, "ModuleDockingNode", "state", state, "crossfeed", crossfeed);
            Same(C(r, g, b), ColorOf(part, saved));
        }

        [Fact]
        public void AToggledLamp_FollowsItsSavedSwitch()
        {
            ConfigNode part = Lamp("ModuleToggleLED", "activeColor", "ModuleCustomColoredEmissive");
            Module(part, "ModuleCustomColoredEmissive", "color", "#0000ff");
            ConfigNode saved = Snapshot();
            Module(saved, "ModuleToggleLED", "status", "True");
            Module(saved, "ModuleCustomColoredEmissive", "color", "#ff0000");
            Same(C(1f, 0f, 0f), ColorOf(part, saved));
            Same(Off, ColorOf(part, Snapshot()));
        }

        [Fact]
        public void Targets_NameRenderersAndTheirIndices()
        {
            Assert.Equal("a/lamp", IndicatorLampColors.SplitTarget("a/lamp:0,4", out HashSet<int> indices));
            Assert.Equal(new HashSet<int> { 0, 4 }, indices);
            Assert.Equal("a/lamp", IndicatorLampColors.SplitTarget("a/lamp", out indices));
            Assert.Null(indices);
            Assert.Equal("a:lamp", IndicatorLampColors.SplitTarget("a:lamp", out indices));
            Assert.Null(indices);

            Assert.True(GhostVisualBuilder.IsIndicatorTarget("a/lamp(Clone)", "a/lamp"));
            Assert.True(GhostVisualBuilder.IsIndicatorTarget("a/lamp", "a/lamp"));
            Assert.False(GhostVisualBuilder.IsIndicatorTarget("a/lamp2(Clone)", "a/lamp"));
        }
    }
}
