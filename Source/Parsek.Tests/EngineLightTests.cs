using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The light a ghost's engines throw with Engine Lighting Relit (todo MOD-LIGHTS-ON-REPLAYS): the
    /// mod's own numbers, and how many may shine at once.
    /// </summary>
    [Collection("Sequential")]
    public class EngineLightTests : IDisposable
    {
        private const uint Pid = 100000u;

        public EngineLightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        /// <summary>The fields and defaults of the mod's EngineLightEffect 1.6.4.1.</summary>
        private sealed class ModFields
        {
#pragma warning disable 0414
            public float _lightPower = 1f, _lightRange = 9f, jitterMultiplier = 0.1f;
            public float exhaustRed = 1f, exhaustGreen = 0.88f, exhaustBlue = 0.68f;
            public float lightOffsetX = 0f, lightOffsetY = 0f, exhaustOffsetZ = 1f, emissiveOffsetZ = 0f;
            public float emissiveRed = 0.6f, emissiveGreen = 0f, emissiveBlue = 0f;
            public float emissiveLogRed = 0.4f, emissiveLogGreen = 0.1f, emissiveLogBlue = 0f;
            public float emissiveQuadRed = 0f, emissiveQuadGreen = 0.5f, emissiveQuadBlue = 0.05f;
            public float engineEmissiveMultiplier = 1.33f;
            public bool enableEmissiveLight = true;
#pragma warning restore 0414
        }

        private static EngineLightPlan Plan(float maxThrust = 215f, float power = 1f, float range = 1f)
            => GhostVisualBuilder.ReadEngineLightPlan(new ModFields(), maxThrust, power, range);

        private static void Near(float expected, float actual) => Assert.InRange(actual, expected - 0.002f, expected + 0.002f);

        [Fact]
        public void ThePlan_IsTheModsFields_WithThePlayersSettings()
        {
            EngineLightPlan plan = Plan(215f, 2f, 0.5f);
            // 215 kN: -4e-7 * 215^2 + 0.0068 * 215 + 0.1304
            Near(2f * 1.57391f, plan.power);
            Assert.Equal((4.5f, 0.1f, 1f, 0f, true),
                (plan.range, plan.flicker, plan.exhaustOffset, plan.emissiveOffset, plan.emissive));
            Assert.Equal(new Color(1f, 0.88f, 0.68f, 1f), plan.exhaust);
            Assert.Equal(new Color(0f, 0.5f, 0.05f, 1f), plan.emissiveQuad);
            Assert.False(GhostVisualBuilder.ReadEngineLightPlan(
                new ModFields { enableEmissiveLight = false }, 1f, 1f, 1f).emissive);
            Assert.Equal(12f, GhostVisualBuilder.ReadEngineLightPlan(
                new ModFields { _lightRange = 50f }, 1f, 1f, 1f).range);
        }

        [Theory]
        [InlineData(1f, 0f, 0.1304f)]
        [InlineData(1f, 2000f, 12.1304f)]
        [InlineData(10f, 4000f, 40f)]
        [InlineData(1f, 20000f, 0f)]
        public void TheLightPower_FollowsTheThrust_InTheModsLimits(float lightPower, float thrust, float expected)
            => Near(expected, GhostPlaybackLogic.EngineLightPower(lightPower, thrust, 1f));

        [Fact]
        public void AnEngine_ThrowsTheModsLight_ByItsPowerAndItsGlow()
        {
            EngineLightPlan plan = Plan();
            EngineLightLevel full = GhostPlaybackLogic.EngineLightLevelAt(plan, 1f, 0f);
            Near(0.5f + 1.57391f * 1.05f * 1.05f, full.intensity);
            Near(8f + 9f * 1.05f, full.range);
            Assert.Equal((1f, plan.exhaust), (full.offset, full.color));

            Assert.Equal(0f, GhostPlaybackLogic.EngineLightLevelAt(plan, 0f, 0f).intensity);
            Assert.Equal(0f, GhostPlaybackLogic.EngineLightLevelAt(plan, 0f, 0.1f).intensity);

            // Shut down and still hot: the glow alone, in its own colour.
            EngineLightLevel hot = GhostPlaybackLogic.EngineLightLevelAt(plan, 0f, 1f);
            Near(1.33f, hot.intensity);
            Assert.Equal((8f, 0f), (hot.range, hot.offset));
            Near(1f, hot.color.r);
            Near(0.6f, hot.color.g);

            EngineLightLevel both = GhostPlaybackLogic.EngineLightLevelAt(plan, 1f, 1f);
            Near(full.intensity + 1.33f, both.intensity);
            Near(full.range, both.range);
            Near(full.intensity / both.intensity, both.offset);
            Near((0.88f * full.intensity * 3f + 0.6f * 1.33f) / (full.intensity * 3f + 1.33f), both.color.g);

            plan.emissive = false;
            Assert.Equal(0f, GhostPlaybackLogic.EngineLightLevelAt(plan, 0f, 1f).intensity);
        }

        private static EngineLightGhostInfo Engine(uint pid, float power) => new EngineLightGhostInfo
        {
            partPersistentId = pid, plan = Plan(),
            engines = new List<EngineGhostInfo> { new EngineGhostInfo { partPersistentId = pid, currentPower = power } },
        };

        [Fact]
        public void ALightFollowsTheStrongestMode_AndGoesOutWithItsPart()
        {
            EngineLightGhostInfo l = Engine(Pid, 0f);
            l.engines.Add(new EngineGhostInfo { partPersistentId = Pid, currentPower = 0.5f });
            Assert.True(GhostPlaybackLogic.SetEngineLightLevel(l, gone: false));
            float half = l.shown.intensity;
            Assert.True(half > 0.5f);
            Assert.False(GhostPlaybackLogic.SetEngineLightLevel(l, gone: false));
            l.glow = new NozzleGlowInfo { writtenLevel = float.NaN };
            Assert.False(GhostPlaybackLogic.SetEngineLightLevel(l, gone: false));
            l.glow.writtenLevel = 1f;
            Assert.True(GhostPlaybackLogic.SetEngineLightLevel(l, gone: false));
            Assert.True(l.shown.intensity > half);
            Assert.True(GhostPlaybackLogic.SetEngineLightLevel(l, gone: true));
            Assert.Equal(0f, l.shown.intensity);
        }

        [Fact]
        public void TheGhostsEngines_AreBoundByPart()
        {
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    { 1ul, new EngineGhostInfo { partPersistentId = Pid } }, { 2ul, new EngineGhostInfo { partPersistentId = Pid } },
                    { 3ul, new EngineGhostInfo { partPersistentId = Pid + 1 } },
                },
                nozzleGlows = new List<NozzleGlowInfo>
                {
                    new NozzleGlowInfo { partPersistentId = Pid, moduleName = "ModuleColorChanger" },
                    new NozzleGlowInfo { partPersistentId = Pid, moduleName = "FXModuleAnimateThrottle" },
                },
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos
                {
                    engineLights = new List<EngineLightGhostInfo>
                    {
                        new EngineLightGhostInfo { partPersistentId = Pid, plan = Plan() },
                        new EngineLightGhostInfo { partPersistentId = Pid + 2, plan = Plan() },
                    },
                },
            };
            GhostPlaybackLogic.BindEngineLights(state);
            List<EngineLightGhostInfo> lights = state.synthesizedMotionInfos.engineLights;
            Assert.Equal((2, state.nozzleGlows[1]), (lights[0].engines.Count, lights[0].glow));
            Assert.Empty(lights[1].engines);
            Assert.Null(lights[1].glow);
        }

        // A cluster of equal engines must not swap its eight lights from frame to frame.
        [Fact]
        public void OnlyTheStrongestShine_AndEqualOnesGoByPlace()
        {
            List<EngineLightGhostInfo> lights = Enumerable.Range(0, 12).Select(i => Engine((uint)i, i == 11 ? 1f : 0.5f)).ToList();
            foreach (EngineLightGhostInfo l in lights) GhostPlaybackLogic.SetEngineLightLevel(l, gone: false);
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 11 },
                Enumerable.Range(0, 12).Where(i => GhostPlaybackLogic.IsAmongStrongest(lights, i, 8)));
        }

        private static List<KeyValuePair<double, int>> Wishes(params (double distance, int count)[] ghosts)
            => ghosts.Select(g => new KeyValuePair<double, int>(g.distance, g.count)).ToList();

        [Fact]
        public void WithManyReplaysOnOnePad_TheNearestGetTheirLights()
        {
            Assert.Equal(double.PositiveInfinity, EngineLightBudget.ReachOf(Wishes((500, 8), (10, 8), (90, 8))));
            Assert.Equal(200.0, EngineLightBudget.ReachOf(Wishes((500, 8), (10, 8), (200, 8), (90, 8))));
            Assert.Equal(90.0, EngineLightBudget.ReachOf(Wishes((95, 8), (10, 8), (90, 8), (91, 8), (80, 6))));
        }

        [Fact]
        public void TheBudget_FollowsTheFrameBefore_AndIsNeverExceeded()
        {
            bool[] Frame(int frame) => new[] { 40.0, 10.0, 30.0, 20.0 }
                .Select(d => EngineLightBudget.Allows(d, 8, frame)).ToArray();
            // No frame before to go by: the first ones drawn get what fits.
            Assert.Equal(new[] { true, true, true, false }, Frame(1000));
            Assert.Equal(new[] { false, true, true, true }, Frame(1001));
            Assert.Equal(new[] { false, true, true, true }, Frame(1002));
            Assert.Equal(new[] { true, true, true, false }, Frame(1010));
            // Ghosts at one and the same distance do not all slip in.
            for (int frame = 1020; frame < 1023; frame++)
                Assert.Equal(3, Enumerable.Range(0, 6).Count(_ => EngineLightBudget.Allows(25.0, 8, frame)));
        }

        [Theory]
        [InlineData("LiquidFuel", true)]
        [InlineData("SolidFuel", true)]
        [InlineData("XenonGas", true)]
        [InlineData("Xenon", false)]
        [InlineData("ElectricCharge", false)]
        public void AnElectricEngine_GivesNoGlowLight_ByTheModsOwnNames(string propellant, bool glows)
            => Assert.Equal(glows, GhostVisualBuilder.IsGlowPropellant(propellant));
    }
}
