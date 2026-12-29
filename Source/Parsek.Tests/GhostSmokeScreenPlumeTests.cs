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
        [InlineData(TimeWarp.Modes.HIGH, false, true)]
        [InlineData(TimeWarp.Modes.LOW, false, false)]
        // RealPlume's nodes ask for it (emitOnUpdate).
        [InlineData(TimeWarp.Modes.LOW, true, true)]
        public void ParticlesAreEmitted_OnTheSideOfTheParticleStepSmokeScreenDoes(TimeWarp.Modes mode, bool asked, bool late)
            => Assert.Equal(late, GhostSmokeScreenEmitter.EmitsLate(mode, asked));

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
            Assert.True(vacuum.Step(1f, 0f, 1f, 0.02f, vacuum.clamp) > 1f);
            Assert.True(seaLevel.Step(1f, 0f, 1f, 0.02f, seaLevel.clamp) < 1f);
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
            Assert.Equal(0f, plume.Evaluate(GhostSmokeScreenPlume.InputsFor(1f, default, 1f), 1f).energy);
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
            for (int i = 0; i < 1000; i++) { size = g.Step(size, age, 1f, dt, g.clamp); age += dt; }
            Assert.InRange(size, 1f + (float)Math.Log(6.0) - 0.01f, 1f + (float)Math.Log(6.0) + 0.01f);

            g.clamp = 2f;
            Assert.Equal(2f, g.Step(1.999f, 0f, 1f, 1f, g.clamp));
            g = new GhostSmokeScreenGrowth { logGrow = -0.9f, logGrowScale = 1f, clamp = 50f };
            Assert.Equal(-0.8f, g.Step(0.1f, 0f, 1f, 1f, g.clamp), 1e-4f);
            Assert.False(new GhostSmokeScreenGrowth { clamp = 50f }.Any);
        }

        // RealPlume's Kerolox-Upper plume boundary at sea level: linGrow -5, logGrow 1, grow -0.99.
        [Fact]
        public void Growth_GoesOnBelowZero_AsTheModsDoes()
        {
            var g = new GhostSmokeScreenGrowth { grow = -0.99f, linGrow = -5f, logGrow = 1f, logGrowScale = 1f, clamp = 50f };
            float size = 1f, age = 0f;
            const float dt = 0.02f;
            for (int i = 0; i < 50; i++) { size = g.Step(size, age, 1f, dt, g.clamp); age += dt; }
            Assert.InRange(size, -2f, -0.5f);

            // The log term's pole is no size.
            var pole = new GhostSmokeScreenGrowth { logGrow = -1f, logGrowScale = 1f, clamp = 50f };
            Assert.Equal(0f, pole.Step(1f, 1f, 1f, dt, pole.clamp));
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

        // RealPlume writes these in every template, switched off or always 1.
        [Fact]
        public void KeysThatChangeNothing_AreNotNamed()
        {
            Assert.Empty(new GhostSmokeScreenPlume(Node("physical = false", "collide = false",
                "angle = 0.0 1.0", "angle = 45.0 1.0", "distance = 0.0 1.0", "distance = 100.0 1.0")).undrawn);
            Assert.Equal(new[] { "angle" },
                new GhostSmokeScreenPlume(Node("angle = 0.0 1.0", "angle = 45.0 0.5")).undrawn);
        }

        // RealPlume 13.3.2, 000_Generic_Plumes/Kerolox_LowerAlt.cfg: the keys of one of its layers.
        private static ConfigNode KeroloxLayer() => Node(
            "modelName = RealPlume/Jade_FX/Engines/Generic/keroEagleStream", "transformName = thrustTransform",
            "emitOnUpdate = true", "decluster = true", "saturationMult = 1.5",
            "alphaMult {", "density = 1 0.8", "density = 0 0.2", "}",
            "randomInitalVelocityOffsetMaxRadius = 0.5", "randConeEmit = 0.3",
            "xyForce {", "density = 1 0.9", "density = 0 1", "}", "zForce = 0.99");

        [Fact]
        public void RealPlumeLayer_GivesItsColourSpreadAndSlowing_AndNamesNothingUndrawn()
        {
            var plume = new GhostSmokeScreenPlume(KeroloxLayer());
            Assert.Empty(plume.undrawn);
            Assert.True(plume.emitOnUpdate);
            Assert.True(plume.decluster);
            Assert.True(plume.recolours);

            GhostSmokeScreenState s = plume.Evaluate(In(1f, 1f), 1f), vacuum = plume.Evaluate(In(1f, 0f), 1f);
            Assert.Equal(1.5f, s.tint.saturation, 1e-4f);
            Assert.Equal(1f, s.tint.brightness);
            Assert.Equal(0.8f, s.tint.alpha, 1e-4f);
            Assert.Equal(0.2f, vacuum.tint.alpha, 1e-4f);
            Assert.Equal(0.3f, s.cone, 1e-4f);
            Assert.Equal(0.5f, s.velocityDisc, 1e-4f);
            Assert.Equal(0.9f, s.keepAcross, 1e-4f);
            Assert.Equal(1f, vacuum.keepAcross, 1e-4f);
            Assert.Equal(0.99f, s.keepAlong, 1e-4f);
        }

        [Fact]
        public void NodeWithoutTheNewKeys_KeepsColourAimAndSpeed()
        {
            var plume = new GhostSmokeScreenPlume(Vs1Flame());
            Assert.False(plume.recolours || plume.emitOnUpdate || plume.decluster);
            Assert.False(new GhostSmokeScreenPlume(Node("alphaMult = 1", "saturationMult = 1.0")).recolours);
            GhostSmokeScreenState s = plume.Evaluate(In(1f, 1f), 1f);
            Assert.Equal(new[] { 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f }, new[]
                { s.tint.saturation, s.tint.brightness, s.tint.alpha, s.keepAcross, s.keepAlong,
                  s.cone, s.velocityDisc, s.ahead, s.randomAhead });
        }

        // The same colour through hue, saturation and value by hand: (0.8, 0.4, 0.2) is hue 20, S 0.75,
        // V 0.8; S 0.375 and V 0.4 give (0.4, 0.3, 0.25).
        [Fact]
        public void Tint_ScalesSaturationAndValue_AndAlpha()
        {
            var tint = new GhostSmokeScreenTint { saturation = 0.5f, brightness = 0.5f, alpha = 0.25f };
            Color c = tint.Apply(new Color(0.8f, 0.4f, 0.2f, 0.8f));
            Assert.Equal(0.4f, c.r, 1e-4f);
            Assert.Equal(0.3f, c.g, 1e-4f);
            Assert.Equal(0.25f, c.b, 1e-4f);
            Assert.Equal(0.2f, c.a, 1e-4f);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.125f, 0.5f)]
        [InlineData(0.5f, 2f)]
        [InlineData(0.875f, 3.5f)]
        [InlineData(1f, 4f)]
        [InlineData(1.5f, 4f)]
        [InlineData(float.NaN, 0f)]
        public void LifeColour_RunsThroughTheModelsFiveKeys(float life, float expected)
        {
            var keys = new Color[5];
            for (int i = 0; i < keys.Length; i++) keys[i] = new Color(i, i, i, i);
            Color c = new GhostSmokeScreenTint { saturation = 1f, brightness = 1f, alpha = 1f }.AtLife(keys, life);
            Assert.Equal(expected, c.r, 1e-4f);
            Assert.Equal(expected, c.a, 1e-4f);
        }

        [Fact]
        public void ConeAim_TiltsTheParticle_AndKeepsItsSpeed()
        {
            Vector3 v = GhostSmokeScreenPlume.AimLocalVelocity(new Vector3(0f, 0f, 5f), 1f, 0f);
            Assert.Equal(5f / (float)Math.Sqrt(2.0), v.x, 1e-4f);
            Assert.Equal(0f, v.y);
            Assert.Equal(v.x, v.z, 1e-4f);
        }

        [Theory]
        [InlineData(0f, 0f, 7f)]
        [InlineData(0f, -3f, 0f)]
        [InlineData(1f, 2f, -3f)]
        public void VelocityDisc_LiesAcrossTheParticlesPath(float x, float y, float z)
        {
            var velocity = new Vector3(x, y, z);
            Vector3 a = GhostSmokeScreenPlume.AcrossVelocity(velocity, 2f, 0f);
            Vector3 b = GhostSmokeScreenPlume.AcrossVelocity(velocity, 0f, 2f);
            Assert.Equal(2f, a.magnitude, 1e-4f);
            Assert.Equal(2f, b.magnitude, 1e-4f);
            Assert.Equal(0f, Vector3.Dot(a, velocity), 1e-4f);
            Assert.Equal(0f, Vector3.Dot(b, velocity), 1e-4f);
            Assert.Equal(0f, Vector3.Dot(a, b), 1e-4f);
        }

        // xyForce is per physics step of 0.02 s: two frames of 0.05 s lose what five steps do.
        [Fact]
        public void Slowing_DoesNotDependOnTheFrameRate()
        {
            float twoFrames = GhostSmokeScreenPlume.Keep(0.9f, 0.05f) * GhostSmokeScreenPlume.Keep(0.9f, 0.05f);
            Assert.Equal((float)Math.Pow(0.9, 5), twoFrames, 1e-4f);
            Assert.Equal(1f, GhostSmokeScreenPlume.Keep(1f, 0.05f));
            // RealPlume's commonest value: no motion across the plume at all.
            Assert.Equal(0f, GhostSmokeScreenPlume.Keep(0f, 0.02f));
        }

        // EmitterOnUpdate: particles[alive - i - 1].remainingLifetime -= dt * i / emitted, i from 1.
        [Fact]
        public void Decluster_TakesLifeOffInSmokeScreensOrder()
        {
            Assert.Equal(0.03f, GhostSmokeScreenPlume.DeclusterLifeLoss(0, 4, 0.04f), 1e-6f);
            Assert.Equal(0.01f, GhostSmokeScreenPlume.DeclusterLifeLoss(2, 4, 0.04f), 1e-6f);
            Assert.Equal(0f, GhostSmokeScreenPlume.DeclusterLifeLoss(3, 4, 0.04f));
        }

        // A model whose own size over life triples: the drawn size is the start size times that curve.
        [Fact]
        public void Clamp_CountsTheModelsOwnGrowth()
        {
            var g = new GhostSmokeScreenGrowth { clamp = 6f };
            Assert.Equal(6f, g.ClampAt(0.5f, 0.1f, 1f));
            Assert.Equal(6f, g.ClampAt(0f, 0f, 3f), 1e-4f);
            Assert.Equal(3f, g.ClampAt(0.5f, 0f, 3f), 1e-4f);
            Assert.Equal(3f, g.ClampAt(0.4f, 0.1f, 3f), 1e-4f);
            Assert.Equal(2f, g.ClampAt(0.99f, 0.5f, 3f), 1e-4f);
            // A shrinking one is held to its larger size, the earlier one.
            Assert.Equal(6f, g.ClampAt(0f, 1f, 0.5f), 1e-4f);
        }

        private sealed class SettingsObject
        {
            public float atmDensityExp = 0.714f;
            public bool forceDecluster = true;
            public int maximumActiveParticles = 1000;
        }

        [Fact]
        public void Settings_ReadFromTheConfig_AndFromTheModsObject()
        {
            GhostSmokeScreenSettings missing = GhostSmokeScreenSettings.Read(null);
            Assert.Equal(1f, missing.densityExponent);
            Assert.False(missing.forceDecluster || missing.forceEmitOnUpdate);
            Assert.Equal(8000, missing.particleLimit);

            // RealPlume's GlobalSettings.cfg.
            GhostSmokeScreenSettings read = GhostSmokeScreenSettings.Read(
                Node("maximumActiveParticles = 6000", "atmDensityExp = 0.5128", "forceEmitOnUpdate = True"));
            Assert.Equal(0.5128f, read.densityExponent, 1e-5f);
            Assert.True(read.forceEmitOnUpdate);
            Assert.Equal(6000, read.particleLimit);
            Assert.Equal(1, GhostSmokeScreenSettings.Read(Node("maximumActiveParticles = 0")).particleLimit);

            GhostSmokeScreenSettings live = GhostSmokeScreenSettings.ReadLive(new SettingsObject());
            Assert.Equal(0.714f, live.densityExponent, 1e-5f);
            Assert.True(live.forceDecluster);
            Assert.False(live.forceEmitOnUpdate);
            Assert.Equal(1000, live.particleLimit);
        }

        [Theory]
        [InlineData(1000, 1000, 0)]
        [InlineData(1001, 1000, 500)]
        [InlineData(1500, 1000, 2)]
        [InlineData(1999, 1000, 1)]
        [InlineData(2000, 1000, -2)]
        [InlineData(3500, 1000, -3)]
        public void Thinning_StepIsSmokeScreensOwn(int particles, int limit, int step)
            => Assert.Equal(step, GhostSmokeScreenThinning.StepFor(particles, limit));

        [Theory]
        [InlineData(0, 0)]
        [InlineData(4, 25)]
        [InlineData(-4, 75)]
        public void Thinning_RemovesEveryNth_OrKeepsEveryNth(int step, int removed)
        {
            int n = 0;
            for (uint i = 1; i <= 100; i++)
                if (GhostSmokeScreenThinning.Removes(step, i)) n++;
            Assert.Equal(removed, n);
        }

        [Fact]
        public void Thinning_HoldsTheLimit_WithoutRemovingAnExcessTwice()
        {
            // One plume of 3,000 particles that live 60 frames: 50 new ones a frame.
            const int start = 2000000, limit = 1000;
            int alive = 3000, lowest = int.MaxValue, last = 0;
            for (int f = 0; f < 300; f++)
            {
                int step = GhostSmokeScreenThinning.Count(start + f, alive, limit), removed = 0;
                for (int i = 0; i < alive; i++)
                    if (step != 0 && GhostSmokeScreenThinning.RemovesNext(step)) removed++;
                GhostSmokeScreenThinning.Uncount(removed);
                last = alive - removed;
                lowest = Math.Min(lowest, last);
                alive = last - last / 60 + 50;
            }
            Assert.InRange(lowest, 900, 1100);
            Assert.InRange(last, 900, 1100);
        }

        [Fact]
        public void Thinning_CountsAllPlumesOfAFrame_AndActsInTheNext()
        {
            const int far = 1000000;
            Assert.Equal(0, GhostSmokeScreenThinning.Count(far, 900, 1000));
            Assert.Equal(0, GhostSmokeScreenThinning.Count(far, 1200, 1000));
            Assert.Equal(-2, GhostSmokeScreenThinning.Count(far + 1, 100, 1000));
            Assert.Equal(-2, GhostSmokeScreenThinning.Count(far + 1, 100, 1000));
            Assert.Equal(0, GhostSmokeScreenThinning.Count(far + 2, 5000, 1000));
            // Nothing was drawn in between, so the old count says nothing.
            Assert.Equal(0, GhostSmokeScreenThinning.Count(far + 9, 100, 1000));
        }

        [Fact]
        public void DensityExponent_BendsTheDensityAlone()
        {
            var air = new EngineGhostInfo().fxAir;
            GhostSmokeScreenInputs plain = GhostSmokeScreenPlume.InputsFor(1f, air, 1f);
            GhostSmokeScreenInputs bent = GhostSmokeScreenPlume.InputsFor(1f, air, 0.5f);
            Assert.Equal((float)Math.Sqrt(plain.density), bent.density, 1e-4f);
            Assert.Equal(plain.externalTemperature, bent.externalTemperature);
            Assert.Equal(0f, GhostSmokeScreenPlume.InputsFor(1f, default, 0.5128f).density);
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
            Assert.Equal(4f, GhostSmokeScreenPlume.InputsFor(1f, default, 1f).externalTemperature);
            GhostSmokeScreenInputs sea = GhostSmokeScreenPlume.InputsFor(0.5f, new EngineGhostInfo().fxAir, 1f);
            Assert.Equal(0.5f, sea.power);
            Assert.Equal(1.225f, sea.density, 1e-4f);
            Assert.Equal(288f, sea.externalTemperature, 1e-4f);
        }
    }
}
