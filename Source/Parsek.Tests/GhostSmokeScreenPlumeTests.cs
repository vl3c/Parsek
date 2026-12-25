using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SmokeScreen's plume arithmetic (<see cref="GhostSmokeScreenPlume"/>), on the nodes B9
    /// Aerospace writes. The expected numbers are worked out from the decompiled 2.9.1.0 code.
    /// </summary>
    public class GhostSmokeScreenPlumeTests
    {
        private static ConfigNode Node(params string[] lines)
        {
            var root = new ConfigNode(GhostSmokeScreenPlume.NodeType);
            var open = new Stack<ConfigNode>();
            open.Push(root);
            foreach (string line in lines)
            {
                if (line == "}") open.Pop();
                else if (line.EndsWith("{", StringComparison.Ordinal))
                    open.Push(open.Peek().AddNode(line.Substring(0, line.Length - 1).Trim()));
                else
                {
                    int at = line.IndexOf('=');
                    open.Peek().AddValue(line.Substring(0, at).Trim(), line.Substring(at + 1).Trim());
                }
            }
            return root;
        }

        private static GhostSmokeScreenInputs In(float power, float density = 0f, float mach = 0f, float external = 288f)
            => new GhostSmokeScreenInputs
            {
                power = power, density = density, mach = mach,
                partTemperature = external, externalTemperature = external
            };

        // Engine_VS1.cfg, b9_vs1_flame.
        private static ConfigNode Vs1Flame() => Node(
            "modelName = B9_Aerospace/FX/HR/KWflamesmall", "transformName = thrust_transform",
            "localPosition = 0, 0, 0.4", "fixedScale = 0.75",
            "emission = 0 0", "emission = 0.3 0.75", "emission = 1 1.25 0 0",
            "speed = 0 1.72", "speed = 1 1.98", "energy = 0 0.1875", "energy = 1 0.5",
            "logGrow {", "density = 1 -0.9", "density = 0.4 1", "density = 0.05 5", "density = 0.005 40", "}",
            "linGrow {", "density = 0.05 0 0 0", "density = 0.005 3", "density = 0 30", "}",
            "size {", "density = 0.05 0.95", "density = 0.03 0.65", "density = 0.02 0.55",
            "density = 0.005 0.5", "density = 0 0.35 0 0", "}");

        // Engine_Jet_Turbofan_F119.cfg, the second b9_jet_f119_smoke (wet).
        private static ConfigNode WetSmoke() => Node(
            "modelName = B9_Aerospace/FX/HR/smokejet", "transformName = thrust_transform", "size = 0.75",
            "energy {", "power = 0 0.2", "power = 1 3.2", "externaltemp = -10 1", "externaltemp = 1 0",
            "mach = 0 1", "mach = 10 10", "}",
            "offset {", "mach = 0 1", "mach = 6 10", "}");

        // ModelMultiShurikenPersistFX.EmitOnUpdate: LateUpdate in the on-rails warp mode (space, 1x
        // included), before Unity's particle step otherwise.
        [Theory]
        [InlineData(TimeWarp.Modes.HIGH, true)]
        [InlineData(TimeWarp.Modes.LOW, false)]
        public void ParticlesAreEmitted_OnTheSideOfTheParticleStepSmokeScreenDoes(TimeWarp.Modes mode, bool late)
            => Assert.Equal(late, GhostSmokeScreenEmitter.EmitsLate(mode));

        [Fact]
        public void B9FlameAtSeaLevel_TakesItsPowerCurvesAndScale()
        {
            GhostSmokeScreenState s = new GhostSmokeScreenPlume(Vs1Flame()).Evaluate(In(1f, 1.2f), 1f);

            Assert.Equal(1.25f, s.emission, 1e-4f);
            Assert.Equal(0.5f, s.energy, 1e-4f);
            Assert.Equal(1.98f * 0.75f, s.speed, 1e-4f);
            Assert.Equal(0.95f * 0.75f, s.size, 1e-4f);
            Assert.Equal(0.75f, s.shape, 1e-4f);
            Assert.Equal(0f, s.offset);
            // The additive force term is 0 when absent, so the asset's own force is off.
            Assert.Equal(0f, s.force);
            Assert.Equal(-0.9f, s.growth.logGrow, 1e-4f);
            Assert.Equal(0f, s.growth.linGrow);
            Assert.Equal(1f, s.growth.logGrowScale);
            Assert.Equal(50f, s.growth.clamp);
        }

        [Fact]
        public void B9FlameInVacuum_ShrinksAtTheNozzleAndSpreadsBehindIt()
        {
            var plume = new GhostSmokeScreenPlume(Vs1Flame());
            GhostSmokeScreenGrowth vacuum = plume.Evaluate(In(1f, 0f), 1f).growth;
            GhostSmokeScreenGrowth seaLevel = plume.Evaluate(In(1f, 1f), 1f).growth;

            Assert.Equal(0.35f * 0.75f, plume.Evaluate(In(1f, 0f), 1f).size, 1e-4f);
            Assert.Equal(40f, vacuum.logGrow, 1e-3f);
            Assert.Equal(30f, vacuum.linGrow, 1e-3f);
            Assert.True(vacuum.Step(1f, 0f, 1f, 0.02f) > 1f);
            Assert.True(seaLevel.Step(1f, 0f, 1f, 0.02f) < 1f);
        }

        [Fact]
        public void PartScale_MultipliesTheNodesOwnScale()
        {
            var plume = new GhostSmokeScreenPlume(Vs1Flame());
            GhostSmokeScreenState one = plume.Evaluate(In(1f, 1f), 1f), two = plume.Evaluate(In(1f, 1f), 2f);
            Assert.Equal(2f * one.size, two.size, 1e-4f);
            Assert.Equal(2f * one.speed, two.speed, 1e-4f);
            Assert.Equal(one.emission, two.emission, 1e-4f);
            Assert.Equal(one.energy, two.energy, 1e-4f);
        }

        [Fact]
        public void SubNodeCurves_MultiplyOverTheInputs_AndOffsetAdds()
        {
            var plume = new GhostSmokeScreenPlume(WetSmoke());
            // The mod's external temperature curve ends at 1 (it was written for degrees C): in
            // kelvin this smoke never lives, in air or in space.
            Assert.Equal(0f, plume.Evaluate(In(1f, 1f), 1f).energy);
            Assert.Equal(0f, plume.Evaluate(GhostSmokeScreenPlume.InputsFor(1f, default), 1f).energy);
            GhostSmokeScreenState cold = plume.Evaluate(In(1f, 1f, 10f, -10f), 1f);
            Assert.Equal(3.2f * 10f, cold.energy, 1e-3f);
            Assert.Equal(1f, plume.Evaluate(In(1f, 1f, 0f), 1f).offset, 1e-4f);
            Assert.Equal(10f, plume.Evaluate(In(1f, 1f, 6f), 1f).offset, 1e-4f);
        }

        [Fact]
        public void PowerValuesOnTheNode_AreReplacedByASubNode_ExceptAConstant()
        {
            var keyed = new GhostSmokeScreenCurve(
                Node("size = 0 2", "size = 1 4", "size {", "density = 0 1", "density = 1 3", "}"), "size");
            Assert.Equal(3f, keyed.Value(In(1f, 1f)), 1e-4f);

            var constant = new GhostSmokeScreenCurve(Node("size = 7", "size {", "density = 0 1", "density = 1 3", "}"), "size");
            Assert.Equal(21f, constant.Value(In(1f, 1f)), 1e-4f);

            var both = new GhostSmokeScreenCurve(Node("size = 7", "size {", "power = 2", "}"), "size");
            Assert.Equal(2f, both.Value(In(1f, 1f)), 1e-4f);
        }

        [Fact]
        public void LogCurve_ReadsTheInputsLog10_AndClampsAtZero()
        {
            var curve = new GhostSmokeScreenCurve(Node("size {", "logdensity = -2 5", "logdensity = 0 1", "}"), "size");
            Assert.Equal(1f, curve.Value(In(1f, 1f)), 1e-4f);
            Assert.Equal(5f, curve.Value(In(1f, 0.01f)), 1e-4f);
            Assert.Equal(5f, curve.Value(In(1f, 0f)), 1e-4f);
        }

        [Fact]
        public void Growth_FollowsTheLogTermsIntegral_AndStopsAtTheClamp()
        {
            var g = new GhostSmokeScreenGrowth { logGrow = 5f, logGrowScale = 1f, clamp = 50f };
            float size = 1f, age = 0f;
            const float dt = 0.001f;
            for (int i = 0; i < 1000; i++) { size = g.Step(size, age, 1f, dt); age += dt; }
            Assert.InRange(size, 1f + (float)Math.Log(6.0) - 0.01f, 1f + (float)Math.Log(6.0) + 0.01f);

            g.clamp = 2f;
            Assert.Equal(2f, g.Step(1.999f, 0f, 1f, 1f));
            g = new GhostSmokeScreenGrowth { logGrow = -0.9f, logGrowScale = 1f, clamp = 50f };
            Assert.Equal(0f, g.Step(0.1f, 0f, 1f, 1f));
            Assert.False(new GhostSmokeScreenGrowth { clamp = 50f }.Any);
        }

        [Fact]
        public void LocalPlumeParticles_LeaveStraightDownTheNozzle()
        {
            Vector3 v = GhostSmokeScreenPlume.AimLocalVelocity(new Vector3(3f, 0f, 4f));
            Assert.Equal(0f, v.x);
            Assert.Equal(0f, v.y);
            Assert.Equal(5f, v.z, 1e-4f);
        }

        [Fact]
        public void KeysThatAreNotDrawn_AreNamed()
        {
            Assert.Empty(new GhostSmokeScreenPlume(Vs1Flame()).undrawn);
            var plume = new GhostSmokeScreenPlume(Node("physical = true", "alpha {", "density = 0 1", "}"));
            Assert.Equal(new[] { "physical", "alpha" }, plume.undrawn);
        }

        [Fact]
        public void NumbersReadTheSameInEveryCulture()
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(0.95f * 0.75f, new GhostSmokeScreenPlume(Vs1Flame()).Evaluate(In(1f, 1f), 1f).size, 1e-4f);
            }
            finally { CultureInfo.CurrentCulture = before; }
        }

        // The whole node was skipped before, so every B9 engine that draws with SmokeScreen flew dark.
        [Fact]
        public void EngineScan_FindsTheSmokeScreenNodes_AndLeavesTheOldRatioCurvesAlone()
        {
            var running = new ConfigNode("running");
            running.AddNode(Vs1Flame());
            var entries = new List<(string nodeType, string transformName, string modelName, Vector3 localPos, Quaternion localRot, string groupName, GhostEngineFxCurves fxCurves)>();
            FloatCurve emission = null, speed = null;
            EngineFxBuilder.ScanEffectsModelFxEntries(new[] { running }, new[] { "running" }, entries, ref emission, ref speed);

            var entry = Assert.Single(entries);
            Assert.Equal("B9_Aerospace/FX/HR/KWflamesmall", entry.modelName);
            Assert.Equal(0.4f, entry.localPos.z, 1e-4f);
            Assert.NotNull(entry.fxCurves.smokeScreen);
            Assert.Null(emission);
            Assert.Null(speed);
        }

        [Fact]
        public void LitSmokeScreenEngine_AsksForTheAir_WithoutAThrustRule()
        {
            var info = new EngineGhostInfo { partPersistentId = 1, usesAirFx = true };
            var state = new GhostPlaybackState { engineInfos = new Dictionary<ulong, EngineGhostInfo> { { 1UL, info } } };
            Assert.False(GhostPlaybackLogic.HasLitAirDrivenFx(state));
            info.currentPower = 0.5f;
            Assert.True(GhostPlaybackLogic.HasLitAirDrivenFx(state));
        }

        [Fact]
        public void AirInputs_KeepSpacesTemperatureInAVacuum()
        {
            Assert.Equal(4f, GhostSmokeScreenPlume.InputsFor(1f, default).externalTemperature);
            GhostSmokeScreenInputs sea = GhostSmokeScreenPlume.InputsFor(0.5f, new EngineGhostInfo().fxAir);
            Assert.Equal(0.5f, sea.power);
            Assert.Equal(1.225f, sea.density, 1e-4f);
            Assert.Equal(288f, sea.externalTemperature, 1e-4f);
        }
    }
}
