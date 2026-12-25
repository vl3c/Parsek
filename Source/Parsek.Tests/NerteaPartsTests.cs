using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Far Future Technologies' own modules on a replayed ship (todo NERTEA-PARTS-2): engines that burn in
    /// pulses, bells that heat up over their own seconds, and the lamps of its reactors and antimatter
    /// tanks. The numbers are those of the mod's configs, version 1.4.2.
    /// </summary>
    [Collection("Sequential")]
    public class NerteaPartsTests : IDisposable
    {
        private const uint Pid = 100000;

        public NerteaPartsTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Node(string name, params string[] pairs)
        {
            var n = new ConfigNode(name);
            for (int i = 0; i < pairs.Length; i += 2) n.AddValue(pairs[i], pairs[i + 1]);
            return n;
        }

        private static ConfigNode Curve(string name, params string[] keys)
        {
            var n = new ConfigNode(name);
            foreach (string k in keys) n.AddValue("key", k);
            return n;
        }

        private static ConfigNode With(ConfigNode node, params ConfigNode[] children)
        {
            foreach (ConfigNode child in children) node.AddNode(child);
            return node;
        }

        private static void Near(double expected, double actual)
            => Assert.InRange(actual, expected - 1e-3, expected + 1e-3);

        // fft-fusion-inertial-laser-1, with round numbers: a pulse of 2 s, 1 s apart at no throttle and
        // back to back at full, two lasers that take turns.
        private static ConfigNode LaserModule() => With(
            Node("MODULE", "name", "ModulePulseEngineAnimator", "engineID", "ReactionProducts", "PulseAnimation", "Pulse",
                "PulseDuration", "2", "PulseVFXTransformName", "B_ICFFusionPoint", "emissiveColorAnimatorID", "throttleColor"),
            Curve("PulseInterval", "0 1", "1 0"), Curve("PulseSpeed", "0 1", "1 1"),
            Curve("lightIntensityCurve", "0 0 0 0", "0.95 0 0 0", "1 10 0 0", "1.5 0 0 0"),
            With(Node("PLUMEFX", "waterfallModuleID", "ReactionProducts", "waterfallControllerName", "custom2"),
                Curve("timeIntensityCurve", "0 0 0 0", "1 1 0 0", "1.3 0 0 0")),
            Laser("laser1Color,laser1GlowColor", "0"), Laser("laser2Color,laser2GlowColor", "1"));

        private static ConfigNode Laser(string ids, string sequence) => With(
            Node("COLORANIMATORFX", "animatorIDs", ids, "sequential", "true", "sequenceID", sequence),
            Curve("timeIntensityCurve", "0 0 0 0", "1 1 0 0", "1.05 0 0 0"));

        private sealed class Rig
        {
            public readonly GhostPulseEngine Pulse;
            public readonly EngineGhostInfo Engine = new EngineGhostInfo { partPersistentId = Pid };
            public readonly WaterfallPlumeController Plume = new WaterfallPlumeController();
            public readonly GhostAnimatedColor[] Lasers = { new GhostAnimatedColor(), new GhostAnimatedColor() };

            public Rig(ConfigNode module)
            {
                PulseEnginePlan plan = PulseEnginePlan.Parse(module);
                Pulse = new GhostPulseEngine
                {
                    partPersistentId = Pid, engineModuleIndex = 0, plan = plan, engine = Engine,
                    emissive = new GhostAnimatedColor(),
                    clip = new ModClipGhostInfo { kind = ModClipKind.Held, seconds = 2.0, writtenPosition = 0.0 },
                };
                foreach (PulseEffectPlan effect in plan.effects)
                {
                    var built = new GhostPulseEffect { plan = effect };
                    if (effect.controllerName != null) built.controllers.Add(Plume);
                    else built.colors.Add(Lasers[effect.sequence]);
                    Pulse.effects.Add(built);
                }
            }

            public void Run(float power, float seconds, float step = 0.1f)
            {
                Engine.currentPower = power;
                int frames = (int)Math.Round(seconds / step);
                for (int i = 0; i < frames; i++) GhostPlaybackLogic.UpdatePulseEngine(Pulse, step);
            }
        }

        #region Pulse engines

        [Fact]
        public void APulseEngine_ReadsItsModule()
        {
            PulseEnginePlan plan = PulseEnginePlan.Parse(LaserModule());
            Assert.Equal("ReactionProducts", plan.engineId);
            Assert.Equal(2f, plan.duration);
            Assert.Equal(10f, plan.lightPeak);
            Assert.Equal(0f, plan.lightDistance);
            Assert.Equal(1, plan.lastSequence);
            Assert.Equal(new[] { 0, 1, -1 }, plan.effects.Select(e => e.sequence));
            Assert.Equal(new[] { "laser1Color", "laser1GlowColor" }, plan.effects[0].animatorIds);
            Assert.Equal("custom2", plan.effects[2].controllerName);
        }

        // fft-fission-orion-5-1: the flash is moved behind the plate, and the five puffs it leaves behind
        // are not drawn but count.
        [Fact]
        public void TheOrion_MovesItsFlash_AndItsPuffsCountInTheSequence()
        {
            ConfigNode m = Node("MODULE", "name", "ModulePulseEngineAnimator", "engineID", "FissionPulse",
                "MovePulseVFX", "true", "PulseVFXDistance", "12");
            for (int i = 0; i < 5; i++)
                m.AddNode(Node("PULSEFX", "waterfallEffectName", "p" + i, "sequential", "true", "sequenceID", i.ToString()));
            PulseEnginePlan plan = PulseEnginePlan.Parse(m);
            Assert.Equal(12f, plan.lightDistance);
            Assert.Equal(4, plan.lastSequence);
            Assert.Empty(plan.effects);
            Assert.Equal(1f, plan.duration);
        }

        [Fact]
        public void APulse_RunsItsCurves_AndTheLasersTakeTurns()
        {
            var rig = new Rig(LaserModule());
            rig.Run(1f, 1.1f);
            Near(1, rig.Plume.pushed);
            Near(1, rig.Lasers[0].writtenLevel);
            Assert.False(rig.Lasers[1].writtenLevel > 0f);
            Assert.Equal(1f, rig.Pulse.emissive.writtenLevel);
            Near(0.5, rig.Pulse.clip.writtenPosition);

            rig.Run(1f, 0.6f);
            Near(0, rig.Plume.pushed);
            Near(0, rig.Lasers[0].writtenLevel);

            // One frame ends the pulse and the next one starts another, with the second laser.
            rig.Run(1f, 0.5f);
            Assert.Equal(1, rig.Pulse.sequence);
            rig.Run(1f, 1.0f);
            Near(1, rig.Lasers[1].writtenLevel);
            Near(0, rig.Lasers[0].writtenLevel);
        }

        [Fact]
        public void HalfThrottle_LeavesAGapBetweenPulses()
        {
            var rig = new Rig(LaserModule());
            rig.Run(0.5f, 2.3f);
            Assert.Equal(0, rig.Pulse.sequence);
            Assert.Equal(0.0, rig.Pulse.clip.writtenPosition);
            rig.Run(0.5f, 0.4f);
            Assert.Equal(1, rig.Pulse.sequence);
        }

        [Fact]
        public void AnEngineThatGoesOut_IsDarkAtOnce_AndItsClipRunsOn()
        {
            var rig = new Rig(LaserModule());
            rig.Run(1f, 1.1f);
            rig.Run(0f, 0.1f);
            Assert.Equal(0f, rig.Plume.pushed);
            Assert.Equal(0f, rig.Lasers[0].writtenLevel);
            Assert.Equal(0f, rig.Pulse.emissive.writtenLevel);
            Near(0.55, rig.Pulse.clip.writtenPosition);
            rig.Run(0f, 5f);
            Assert.Equal(1.0, rig.Pulse.clip.writtenPosition);
            // And the next burn starts a pulse from its beginning.
            rig.Run(1f, 0.1f);
            Assert.Equal(0.0, rig.Pulse.clip.writtenPosition);
        }

        // fft-fusion-inertial-magnetic-1 has two modes on one clip.
        [Fact]
        public void TheOtherMode_TakesTheClipOver()
        {
            var first = new Rig(LaserModule());
            var second = new Rig(LaserModule());
            second.Pulse.clip = first.Pulse.clip;
            first.Pulse.others.Add(second.Pulse);
            second.Pulse.others.Add(first.Pulse);
            first.Run(1f, 1.1f);
            first.Run(0f, 0.1f);
            second.Run(1f, 0.1f);
            Assert.Equal(0.0, first.Pulse.clip.writtenPosition);
            first.Run(0f, 0.5f);
            Assert.Equal(0.0, first.Pulse.clip.writtenPosition);
            second.Run(1f, 1f);
            Near(0.5, first.Pulse.clip.writtenPosition);
        }

        // Two modes of one part share their glows: the one that is not running must not darken them.
        [Fact]
        public void AnEngineThatNeverRan_WritesNothing()
        {
            var rig = new Rig(LaserModule());
            rig.Plume.pushed = 0.7f;
            rig.Pulse.emissive.writtenLevel = 0.7f;
            rig.Run(0f, 3f);
            Assert.Equal(0.7f, rig.Plume.pushed);
            Assert.Equal(0.7f, rig.Pulse.emissive.writtenLevel);
        }

        [Fact]
        public void UnderHighWarp_TheEngineBurnsSteadily_AndPulsesAgainAfter()
        {
            var rig = new Rig(LaserModule());
            rig.Run(1f, 20f, step: 2f);
            Assert.Equal(1f, rig.Plume.pushed);
            Assert.All(rig.Lasers, l => Assert.Equal(1f, l.writtenLevel));
            Assert.Equal(0.0, rig.Pulse.clip.writtenPosition);
            rig.Run(1f, 0.1f);
            Assert.All(rig.Lasers, l => Assert.Equal(0f, l.writtenLevel));
            Assert.Equal(0f, rig.Plume.pushed);
            rig.Run(1f, 1f);
            Near(1, rig.Lasers[0].writtenLevel);
            Assert.Equal(0f, rig.Lasers[1].writtenLevel);
        }

        [Fact]
        public void ARestart_GoesBackToTheFirstLaser()
        {
            var rig = new Rig(LaserModule());
            rig.Run(1f, 3.2f);
            Assert.Equal(1, rig.Pulse.sequence);
            GhostPlaybackLogic.RestartPulseEngine(rig.Pulse);
            Assert.Equal(0, rig.Pulse.sequence);
            Assert.Equal(0.0, rig.Pulse.clip.writtenPosition);
            Assert.All(rig.Lasers, l => Assert.Equal(0f, l.writtenLevel));
        }

        // The plumes of these engines hang on controllers Waterfall leaves to other modules.
        [Fact]
        public void AControllerThePulsesSet_IsDrawn_AndBelongsToItsEngine()
        {
            ConfigNode part = With(new ConfigNode("PART"), LaserModule());
            List<PulseEnginePlan> plans = PulseEnginePlan.ParseAll(part);
            Dictionary<string, string> pushed = PulseEnginePlan.PushedControllers(plans, "ReactionProducts", false);
            Assert.Null(PulseEnginePlan.PushedControllers(plans, "other", true));

            ConfigNode effect = Node("EFFECT", "name", "flare", "parentName", "thrustTransform");
            effect.AddNode(Node("MODEL", "path", "Waterfall/FX/fx-cylinder"));
            effect.AddNode(With(Node("FLOATMODIFIER", "name", "m", "controllerName", "custom2", "transformName", "Cylinder",
                "floatName", "_Brightness", "combinationType", "REPLACE"), Curve("floatCurve", "0 0 0 1", "1 1 1 0")));
            ConfigNode module = With(Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "ReactionProducts"),
                Node("CONTROLLER", "name", "custom2", "linkedTo", "custom"), effect);

            WaterfallPlumeModulePlan drawn = WaterfallPlumePlan.ParseModule(module, null, null, pushed);
            Assert.Single(drawn.effects);
            Assert.Equal(WaterfallPlumeInput.Pushed, drawn.controllers[0].input);
            Assert.Equal("ReactionProducts", drawn.controllers[0].engineId);
            Assert.True(WaterfallPlumePlan.IsEngineInput(WaterfallPlumeInput.Pushed));
            Assert.Empty(WaterfallPlumePlan.ParseModule(module, null, null).effects);
        }

        [Fact]
        public void APushedController_CarriesItsValueToThePlume()
        {
            var set = new WaterfallPlumeSet
            {
                plan = new WaterfallPlumeModulePlan(),
                controllers = new[]
                {
                    new WaterfallPlumeController
                    {
                        plan = new WaterfallControllerPlan { input = WaterfallPlumeInput.Pushed }, pushed = 0.4f,
                    },
                },
            };
            WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f });
            Assert.Equal(0.4f, set.controllers[0].values[0]);
        }

        [Fact]
        public void AnEffectWithoutAModuleId_FeedsThePartsFirstWaterfallModule()
        {
            var effect = new PulseEffectPlan();
            Assert.True(effect.Feeds("any", true));
            Assert.False(effect.Feeds("any", false));
        }

        #endregion

        #region Curves and glows

        // Stock smooths a key written with two values, so a curve of two such keys is a straight line.
        [Theory]
        [InlineData("0 0", "1 1", 0.25f, 0.25)]
        [InlineData("0 0 0 0", "1 1 0 0", 0.25f, 0.15625)]
        [InlineData("0 1", "1 0", 0.1f, 0.9)]
        [InlineData("0 1", "1 0", 7f, 0.0)]
        public void AStockCurve_IsAStraightLineOnlyWithoutTangents(string a, string b, float at, double expected)
            => Near(expected, WaterfallLightFxPlan.EvaluateCurve(
                WaterfallLightFxPlan.ParseStockCurve(Curve("c", a, b)), at));

        [Fact]
        public void AStockCurve_OfThreeKeysIsSmooth_AndNoneIsZero()
        {
            List<WaterfallCurveKey> keys = WaterfallLightFxPlan.ParseStockCurve(Curve("c", "0 0", "1 1", "2 0"));
            Assert.Equal(new[] { 1f, 0f, -1f }, keys.Select(k => k.inTangent));
            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateCurve(WaterfallLightFxPlan.ParseStockCurve(null), 1f));
        }

        private static ConfigNode ColorAnimator(string id, string rate, string scale) => With(
            Node("MODULE", "name", "ModuleColorAnimator", "moduleID", id, "animRate", rate, "colorScale", scale),
            Curve("redCurve", "0 0", "1 1"), Curve("greenCurve", "0 0", "1 0.5"),
            Curve("blueCurve", "0 0", "1 0"), Curve("alphaCurve", "0 1", "1 1"));

        [Fact]
        public void AColourAnimator_ScalesEveryChannel()
        {
            Color[] samples = GhostVisualBuilder.SampleColorAnimator(ColorAnimator("heatColor", "0.025", "2"));
            Assert.Equal(GhostVisualBuilder.NozzleGlowSampleCount, samples.Length);
            Assert.Equal(new Color(0f, 0f, 0f, 2f), samples[0]);
            Color half = samples[samples.Length / 2], full = samples[samples.Length - 1];
            Near(1, half.r);
            Near(2, full.r);
            Near(1, full.g);
        }

        private static NozzleGlowInfo Bell(string rate, float persisted = 0f)
            => GhostVisualBuilder.NewColorAnimatorGlow(Pid,
                new ThrottleGlowDriver { moduleIds = new[] { "heatColor" }, moduleIndices = new[] { 0 }, responseSpeed = 1f },
                ColorAnimator("heatColor", rate, "1"), persisted);

        private static GhostPlaybackState StateWith(double startUT, NozzleGlowInfo glow)
        {
            var state = new GhostPlaybackState
            {
                heatInfos = new Dictionary<uint, HeatGhostInfo>
                {
                    { Pid, new HeatGhostInfo { partPersistentId = Pid, nozzleGlows = new List<NozzleGlowInfo> { glow } } },
                },
            };
            GhostPlaybackLogic.BindNozzleGlows(state, new Recording { ExplicitStartUT = startUT, ExplicitEndUT = startUT + 1000 });
            return state;
        }

        // 0.025 a second: a bell at 40 % throttle glows at 0.4 after 16 s and stays there. A stock
        // colour changer would have run to one end or the other.
        [Fact]
        public void ABell_HeatsToTheThrottleAtItsOwnRate_AndCoolsBack()
        {
            NozzleGlowInfo g = Bell("0.025");
            Assert.True(g.rampsToLevel);
            GhostPlaybackState state = StateWith(100.0, g);
            void At(PartEventType type, double ut, float value) => GhostPlaybackLogic.ApplyNozzleGlowEvent(state, new PartEvent
            {
                ut = ut, partPersistentId = Pid, eventType = type, value = value, moduleIndex = 0,
            });
            At(PartEventType.EngineIgnited, 100.0, 0.4f);
            GhostPlaybackLogic.UpdateNozzleGlows(state, 108.0);
            Near(0.2, g.writtenLevel);
            GhostPlaybackLogic.UpdateNozzleGlows(state, 116.0);
            Near(0.4, g.writtenLevel);
            GhostPlaybackLogic.UpdateNozzleGlows(state, 200.0);
            Near(0.4, g.writtenLevel);
            Assert.Same(g, GhostPlaybackLogic.RestingNozzleGlow(g, out float rest));
            Near(0.4, rest);
            At(PartEventType.EngineShutdown, 200.0, 0f);
            GhostPlaybackLogic.UpdateNozzleGlows(state, 204.0);
            Near(0.3, g.writtenLevel);
            GhostPlaybackLogic.UpdateNozzleGlows(state, 300.0);
            Assert.Equal(0f, g.writtenLevel);
        }

        #endregion

        #region Lamps

        private static ConfigNode TankConfig(string cost = "0.05") => With(new ConfigNode("PART"), Node("MODULE",
            "name", "ModuleAntimatterTank", "FuelName", "Antimatter", "ContainmentCost", cost,
            "OnLightAnimatorName", "onColor", "OffLightAnimatorName", "offColor", "AlertLightAnimatorName", "alertColor"));

        [Theory]
        [InlineData("10", "True", "0.05", 1f)]
        [InlineData("10", null, "0.05", 1f)]
        [InlineData("10", "False", "0.05", 0f)]
        [InlineData("0", "True", "0.05", 0f)]
        [InlineData("10", "True", "0", 0f)]
        public void AnAntimatterTank_IsGreenWhileItHoldsItsFuel(string amount, string contained, string cost, float green)
        {
            ConfigNode part = With(new ConfigNode("PART"),
                Node("RESOURCE", "name", "Antimatter", "amount", amount, "maxAmount", "100"),
                contained == null ? Node("MODULE", "name", "ModuleAntimatterTank")
                    : Node("MODULE", "name", "ModuleAntimatterTank", "ContainmentEnabled", contained));
            Dictionary<string, float> levels = GhostVisualBuilder.AntimatterLampLevels(TankConfig(cost), part);
            Assert.Equal(green, levels["onColor"]);
            Assert.Equal(1f - green, levels["offColor"]);
            Assert.False(levels.ContainsKey("alertColor"));
        }

        [Fact]
        public void APartThatIsNoAntimatterTank_HasNoLampLevels()
            => Assert.Empty(GhostVisualBuilder.AntimatterLampLevels(new ConfigNode("PART"), new ConfigNode("PART")));

        [Theory]
        [InlineData("FusionReactor")]
        [InlineData("ModuleFusionEngine")]
        public void AFusionReactor_IsRecordedAsALamp(string module)
        {
            ModPartModuleRow row = Assert.Single(ModPartModuleTable.Rows, r => r.moduleName == module);
            Assert.Equal(ModPartStateFamily.Light, row.family);
            Assert.Equal("Enabled", row.stateField);
            Assert.True(ModPartModuleTable.IsFusionReactor(module));
            Assert.False(ModPartModuleTable.IsFusionReactor("WildBlueLamp"));
        }

        [Fact]
        public void AFusionReactorsModeLamp_HasTheSavedModesColour()
        {
            ConfigNode config = With(Node("MODULE", "name", "FusionReactor"),
                Node("FUSIONMODE", "ModeID", "Deuterium", "ModeColor", "0.388, 0.968, 1.0, 0.5"),
                Node("FUSIONMODE", "ModeID", "He3", "ModeColor", "1, 0, 0, 0.5"));
            Color first = GhostVisualBuilder.FusionModeColor(config, null);
            Near(0.388, first.r);
            Near(0.5, first.a);
            Assert.Equal(1f, GhostVisualBuilder.FusionModeColor(config, Node("MODULE", "currentModeIndex", "1")).r);
            Assert.Equal(Color.clear, GhostVisualBuilder.FusionModeColor(config, Node("MODULE", "currentModeIndex", "9")));
        }

        // RechargeCapacitors: charge * round(charge * lamps) - index.
        [Theory]
        [InlineData(1f, 0, 0.5)]
        [InlineData(1f, 3, 0.5)]
        [InlineData(0.5f, 0, 0.5)]
        [InlineData(0.5f, 1, 0.0)]
        [InlineData(0.75f, 2, 0.125)]
        [InlineData(0f, 0, 0.0)]
        public void AFusionReactorsChargeLamps_LightOneAfterAnother(float share, int lamp, double alpha)
            => Near(alpha, GhostVisualBuilder.FusionChargeColor(share, lamp, 4).a);

        [Theory]
        [InlineData("250", 0.5f)]
        [InlineData("900", 1f)]
        [InlineData(null, 0f)]
        public void AFusionReactorsCharge_IsAShareOfItsStartCharge(string charge, float expected)
            => Assert.Equal(expected, GhostVisualBuilder.FusionChargeShare(Node("MODULE", "ChargeGoal", "500"),
                charge == null ? null : Node("MODULE", "CurrentCharge", charge)));

        #endregion
    }
}
