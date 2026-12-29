using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost engine draws the Waterfall plume the real one shows (todo GHOST-WATERFALL-PLUMES):
    /// the config reading, and the per-frame evaluation against the powers the part events set. The
    /// component writes need a live game (lanes PP-6 and PP-8); a set here has none.
    /// </summary>
    [Collection("Sequential")]
    public class WaterfallPlumeTests : IDisposable
    {
        public WaterfallPlumeTests() => ParsekLog.SuppressLogging = true;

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

        // StockWaterfallEffects' Terrier: three legacy controllers and one library template.
        private static ConfigNode TerrierModule()
        {
            ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "terrierFX", "engineID", "basicEngine");
            m.AddNode(Node("CONTROLLER", "name", "atmosphereDepth", "linkedTo", "atmosphere_density"));
            m.AddNode(Node("CONTROLLER", "name", "throttle", "linkedTo", "throttle"));
            m.AddNode(Node("CONTROLLER", "name", "random", "linkedTo", "random", "range", "-1,1"));
            m.AddNode(Node("TEMPLATE", "templateName", "upper", "overrideParentTransform", "thrustTransform",
                "position", "0,0,0.11", "rotation", "0,0,0", "scale", "0.97,0.97,1"));
            return m;
        }

        private static ConfigNode Effect(string name, string shader = "Waterfall/Additive (Dynamic)")
        {
            ConfigNode e = Node("EFFECT", "name", name, "parentName", "thrustTransform");
            ConfigNode model = e.AddNode("MODEL");
            model.AddValue("path", "Waterfall/FX/fx-cylinder");
            model.AddValue("scaleOffset", "1,1,1");
            model.AddNode(Node("MATERIAL", "transform", "Cylinder", "shader", shader));
            return e;
        }

        private static ConfigNode Modifier(string type, string controller, string mode, string transform, params string[] rest)
        {
            ConfigNode m = Node(type, "name", "m", "controllerName", controller, "transformName", transform,
                "combinationType", mode);
            for (int i = 0; i < rest.Length; i += 2) m.AddValue(rest[i], rest[i + 1]);
            return m;
        }

        // The shape of waterfall-kerolox-upper-1's plume: brightness by throttle and air, length by
        // air, and a flicker on a second float.
        private static ConfigNode UpperTemplate()
        {
            ConfigNode t = Node("EFFECTTEMPLATE", "templateName", "upper");
            ConfigNode plume = t.AddNode(Effect("plume"));
            ConfigNode bright = Modifier("FLOATMODIFIER", "throttle", "REPLACE", "Cylinder", "floatName", "_Brightness");
            bright.AddNode(Curve("floatCurve", "0 0 0 1", "1 1 1 0"));
            plume.AddNode(bright);
            ConfigNode air = Modifier("FLOATMODIFIER", "atmosphereDepth", "MULTIPLY", "Cylinder", "floatName", "_Brightness");
            air.AddNode(Curve("floatCurve", "0 1 0 -0.5", "1 0.5 -0.5 0"));
            plume.AddNode(air);
            ConfigNode noise = Modifier("FLOATMODIFIER", "throttle", "REPLACE", "Cylinder", "floatName", "_Noise",
                "useRandomness", "True", "randomnessController", "random", "randomnessScale", "0.1");
            noise.AddNode(Curve("floatCurve", "0 2", "1 2"));
            plume.AddNode(noise);
            ConfigNode scale = Modifier("SCALEMODIFIER", "atmosphereDepth", "REPLACE", "Cylinder");
            scale.AddNode(Curve("xCurve", "0 4", "1 4"));
            scale.AddNode(Curve("yCurve", "0 10 0 -8", "1 2 -8 0"));
            scale.AddNode(Curve("zCurve", "0 4", "1 4"));
            plume.AddNode(scale);
            return t;
        }

        private static Func<string, ConfigNode> Library(params ConfigNode[] templates)
            => name => templates.FirstOrDefault(t => t.GetValue("templateName") == name);

        private static WaterfallPlumeModulePlan Terrier()
            => WaterfallPlumePlan.ParseModule(TerrierModule(), null, Library(UpperTemplate()));

        // One instance an effect, bound to an engine or a thruster block, with no components.
        private static WaterfallPlumeSet Build(WaterfallPlumeModulePlan plan, EngineGhostInfo engine = null,
            RcsGhostInfo rcs = null, int nozzles = 1)
        {
            var set = new WaterfallPlumeSet
            {
                plan = plan,
                controllers = plan.controllers.Select(c => new WaterfallPlumeController
                {
                    plan = c, engine = engine, rcs = rcs, nozzles = Enumerable.Range(0, nozzles).ToArray(),
                    values = new float[c.input == WaterfallPlumeInput.Rcs ? nozzles : 1],
                }).ToArray(),
            };
            foreach (WaterfallPlumeEffectPlan effect in plan.effects)
                for (int i = 0; i < nozzles; i++)
                    set.instances.Add(new WaterfallPlumeInstance
                    {
                        plan = effect, index = i,
                        intensity = effect.intensityDrives.Select(d => new WaterfallPlumeDrive { plan = d }).ToArray(),
                        others = effect.otherDrives.Select(d => new WaterfallPlumeDrive { plan = d }).ToArray(),
                        groupHidden = new bool[effect.groups], groupStale = new bool[effect.groups],
                    });
            return set;
        }

        private static WaterfallPlumeFrame Frame(float dt = 0.02f, float air = 0f, double distance = 10.0)
            => new WaterfallPlumeFrame { deltaTime = dt, air = air, distance = distance };

        private static float Bright(WaterfallPlumeSet set, int instance = 0) => set.instances[instance].intensity[0].last.x;

        private static WaterfallPlumeDrive Other(WaterfallPlumeSet set, WaterfallDriveTarget target)
            => set.instances[0].others.Single(d => d.plan.target == target);

        private static void Near(double expected, double actual)
            => Assert.InRange(actual, expected - 1e-3, expected + 1e-3);

        // ----- reading the config -----

        [Fact]
        public void TheTerrier_ReadsItsControllersTemplateAndDrives()
        {
            WaterfallPlumeModulePlan plan = Terrier();
            Assert.Equal(new[] { WaterfallPlumeInput.Air, WaterfallPlumeInput.Throttle, WaterfallPlumeInput.Random },
                plan.controllers.Select(c => c.input));
            Assert.True(plan.hasEngineInput && plan.usesAir && !plan.hasRcsInput && !plan.isLamp);
            Assert.Empty(plan.skipped);
            WaterfallPlumeEffectPlan effect = Assert.Single(plan.effects);
            Assert.Equal("thrustTransform", effect.look.parentName);
            Near(0.11, effect.look.templatePosition.z);
            Near(0.97, effect.look.templateScale.x);
            // Two modifiers on one property are one drive, in the config's order.
            Assert.Equal(2, Assert.Single(effect.intensityDrives).steps.Count);
            Assert.Equal(2, effect.otherDrives.Count);
            Assert.False(effect.nearOnly);
        }

        [Fact]
        public void AConfigWithoutAVersion_MovesItsThrottleOnceAModifier()
        {
            // Waterfall counts a modifier at its Init and again as it joins an integrator.
            WaterfallPlumeModulePlan plan = Terrier();
            Near(400, plan.controllers[1].responseRateUp);

            ConfigNode current = TerrierModule();
            current.AddValue("version", "FixedRampRates");
            plan = WaterfallPlumePlan.ParseModule(current, null, Library(UpperTemplate()));
            Near(100, plan.controllers[1].responseRateUp);
        }

        [Fact]
        public void AnUpgradedIgnition_PlaysInItsShareOfTheTime()
        {
            var c = new WaterfallControllerPlan
            {
                input = WaterfallPlumeInput.EngineEvent, eventDuration = 2f, referencingModifiers = 4,
                curve = WaterfallLightFxPlan.ParseCurve(Curve("eventCurve", "0 0 0 1", "2 2 1 0")),
            };
            WaterfallPlumePlan.UpgradeInitialVersion(new List<WaterfallControllerPlan> { c });
            Near(0.5, c.eventDuration);
            Near(0.5, c.curve[1].time);
            Near(4, c.curve[1].inTangent);
            Near(1, WaterfallLightFxPlan.EvaluateCurve(c.curve, 0.25f));
        }

        [Fact]
        public void ANewFormatControllerNode_IsReadByItsName()
        {
            ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "m");
            m.AddNode(Node("ENGINEEVENTCONTROLLER", "name", "ignite", "eventName", "ignition", "eventDuration", "3"));
            m.AddNode(Node("REMAPCONTROLLER", "name", "remap", "sourceController", "ignite"));
            m.AddNode(Node("RANDOMNESSCONTROLLER", "name", "noise", "noiseType", "perlin", "scale", "2", "minimum", "1"));
            m.AddNode(Node("GIMBALCONTROLLER", "name", "gimbal"));
            List<WaterfallControllerPlan> c = WaterfallPlumePlan.ParseModule(m, null, null).controllers;
            Assert.True(c[0].onIgnition);
            Assert.Equal(0, c[1].sourceIndex);
            Assert.Equal(0f, c[1].responseRateUp);
            Assert.True(c[2].perlin);
            Assert.Equal(WaterfallPlumeInput.Rest, c[3].input);
            Assert.False(WaterfallPlumePlan.TryClassifyController(Node("EFFECT"), out _));
        }

        [Fact]
        public void WhatAGhostCannotRead_LeavesOnlyThatEffectOut()
        {
            ConfigNode m = TerrierModule();
            m.AddNode(Node("CONTROLLER", "name", "custom", "linkedTo", "custom"));
            ConfigNode t = UpperTemplate();
            ConfigNode odd = t.AddNode(Effect("odd"));
            odd.AddNode(Modifier("FLOATMODIFIER", "custom", "REPLACE", "Cylinder", "floatName", "_Brightness"));
            ConfigNode scroll = t.AddNode(Effect("scroll"));
            scroll.AddNode(Modifier("UVOFFSETMODIFIER", "throttle", "REPLACE", "Cylinder"));
            ConfigNode asset = t.AddNode(Effect("asset"));
            asset.GetNode("MODEL").AddValue("asset", "smoke-prefab");
            ConfigNode orphan = t.AddNode(Effect("orphan"));
            orphan.AddNode(Modifier("FLOATMODIFIER", "nobody", "REPLACE", "Cylinder", "floatName", "_Brightness"));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(m, null, Library(t));
            Assert.Equal(new[] { "plume", "orphan" }, plan.effects.Select(e => e.look.name));
            Assert.Empty(plan.effects[1].intensityDrives);
            Assert.Equal(3, plan.skipped.Count);
            Assert.Contains("custom", plan.skipped[0]);
        }

        [Fact]
        public void AHeatShimmerAndAPlumeLight_AreForTheNearCameraOnly()
        {
            ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX");
            m.AddNode(Effect("shimmer", "Waterfall/Distortion (Dynamic)"));
            ConfigNode glow = Effect("glow");
            glow.GetNode("MODEL").RemoveNodes("MATERIAL");
            glow.GetNode("MODEL").AddNode(Node("LIGHT", "transform", "Light", "intensity", "2", "range", "30", "lightType", "Spot"));
            m.AddNode(glow);
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(m, null, null);
            Assert.True(plan.effects.All(e => e.nearOnly));
            Assert.Equal(LightType.Spot, plan.effects[1].lights[0].type);
        }

        [Fact]
        public void ASwitchedSubtype_ReplacesTheModulesTemplates()
        {
            ConfigNode data = Node("DATA");
            data.AddNode(Node("TEMPLATE", "templateName", "other", "scale", "2,2,2"));
            ConfigNode other = Node("EFFECTTEMPLATE", "templateName", "other");
            other.AddNode(Effect("otherPlume"));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(TerrierModule(), data, Library(UpperTemplate(), other));
            Assert.Equal("otherPlume", Assert.Single(plan.effects).look.name);
        }

        [Fact]
        public void ALampsModule_IsLeftToTheLampPath()
        {
            ConfigNode m = TerrierModule();
            m.AddNode(Node("CONTROLLER", "name", "light", "linkedTo", "light"));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(m, null, Library(UpperTemplate()));
            Assert.True(plan.isLamp);
            Assert.Empty(plan.effects);
        }

        // ----- a frame -----

        [Fact]
        public void APlume_FollowsTheEnginesPowerAndTheAir()
        {
            var engine = new EngineGhostInfo { currentPower = 1f };
            WaterfallPlumeSet set = Build(Terrier(), engine);
            WaterfallPlumeEval.Update(set, Frame());
            Assert.True(set.anyVisible);
            Near(1, Bright(set));
            Near(10, Other(set, WaterfallDriveTarget.Scale).last.y);

            WaterfallPlumeEval.Update(set, Frame(air: 1f));
            Near(0.5, Bright(set));
            Near(2, Other(set, WaterfallDriveTarget.Scale).last.y);

            engine.currentPower = 0.5f;
            WaterfallPlumeEval.Update(set, Frame(air: 1f));
            Near(0.25, Bright(set));
        }

        [Fact]
        public void AnEngineThatIsOff_ShowsNothingAndCostsNoWrite()
        {
            var engine = new EngineGhostInfo();
            WaterfallPlumeSet set = Build(Terrier(), engine);
            WaterfallPlumeEval.Update(set, Frame());
            Assert.False(set.anyVisible);
            Assert.False(set.instances[0].intensity[0].drawn);
            Assert.False(Other(set, WaterfallDriveTarget.Scale).written);
            Assert.Equal(0, WaterfallPlumeEval.Update(set, Frame(air: 0.01f)));

            // Lit again in thicker air, what was skipped in the dark is written.
            engine.currentPower = 1f;
            WaterfallPlumeEval.Update(set, Frame(air: 1f));
            Near(2, Other(set, WaterfallDriveTarget.Scale).last.y);

            engine.currentPower = 0f;
            WaterfallPlumeEval.Update(set, Frame(air: 1f));
            Assert.False(set.anyVisible);
            Assert.Equal(0, WaterfallPlumeEval.Update(set, Frame(air: 1f)));
        }

        [Fact]
        public void AFlicker_MovesWhileLitAndOnlyWithinItsRange()
        {
            WaterfallPlumeSet set = Build(Terrier(), new EngineGhostInfo { currentPower = 1f });
            var seen = new HashSet<float>();
            for (int i = 0; i < 20; i++)
            {
                WaterfallPlumeEval.Update(set, Frame());
                float noise = Other(set, WaterfallDriveTarget.Float).last.x;
                Assert.InRange(noise, 1.9f, 2.1f);
                seen.Add(noise);
            }
            Assert.True(seen.Count > 10);
            Near(1, Bright(set));
        }

        [Fact]
        public void ASlowThrottle_RampsButStartsWhereTheRecordingStandsAfterAGap()
        {
            ConfigNode m = TerrierModule();
            m.GetNodes("CONTROLLER")[1].AddValue("responseRateUp", "1");
            m.AddValue("version", "FixedRampRates");
            var engine = new EngineGhostInfo();
            WaterfallPlumeSet set = Build(WaterfallPlumePlan.ParseModule(m, null, Library(UpperTemplate())), engine);
            WaterfallPlumeEval.Update(set, Frame());
            engine.currentPower = 1f;
            WaterfallPlumeEval.Update(set, Frame(dt: 0.25f));
            Near(0.25, Bright(set));
            set.snap = true;
            WaterfallPlumeEval.Update(set, Frame(dt: 0.25f));
            Near(1, Bright(set));
        }

        // One effect drawn by an ignition curve; with a throttle, a second one that follows the engine.
        private static WaterfallPlumeModulePlan Flash(bool throttle = false, string duration = "1", string eventName = "ignition")
        {
            ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX", "version", "FixedRampRates");
            ConfigNode c = Node("ENGINEEVENTCONTROLLER", "name", "ignite", "eventName", eventName, "eventDuration", duration);
            c.AddNode(Curve("eventCurve", "0 0 0 0", "0.1 1 0 0", "1 0 0 0"));
            m.AddNode(c);
            m.AddNode(Node("THROTTLECONTROLLER", "name", "throttle"));
            foreach (string source in throttle ? new[] { "ignite", "throttle" } : new[] { "ignite" })
            {
                ConfigNode flash = Effect(source);
                ConfigNode mod = Modifier("FLOATMODIFIER", source, "REPLACE", "Cylinder", "floatName", "_Brightness");
                mod.AddNode(Curve("floatCurve", "0 0 0 1", "1 1 1 0"));
                flash.AddNode(mod);
                m.AddNode(flash);
            }
            return WaterfallPlumePlan.ParseModule(m, null, null);
        }

        // The curve is read at the seconds since the recorded ignition (GhostEngineEdgeTests).
        [Fact]
        public void AnIgnition_PlaysOnceFromItsRecordedMomentAndNotWithoutOne()
        {
            var engine = new EngineGhostInfo();
            WaterfallPlumeSet set = Build(Flash(), engine);
            WaterfallPlumeFrame At(double ut) => new WaterfallPlumeFrame { deltaTime = 0.1f, distance = 10.0, ut = ut };
            WaterfallPlumeEval.Update(set, At(49.9));
            Assert.False(set.anyVisible);
            engine.currentPower = 1f;
            engine.edge = new GhostEngineEdge { known = true, lit = true, startUT = 50.0, stopUT = double.NaN };
            WaterfallPlumeEval.Update(set, At(50.1));
            Near(1, Bright(set));
            WaterfallPlumeEval.Update(set, At(50.5));
            Assert.InRange(Bright(set), 0.05f, 0.95f);
            for (int i = 1; i < 20; i++) { WaterfallPlumeEval.Update(set, At(51.0 + 0.1 * i)); Assert.False(set.anyVisible); }

            engine.edge.startUT = double.NaN;
            WaterfallPlumeEval.Update(set, At(50.1));
            Assert.False(set.anyVisible);
        }

        [Fact]
        public void GrowthSeconds_IsTheClimbOfTheSlowestThrottle_AtTheRatesWaterfallUses()
        {
            // PP-141 2026-12-29: Pasiphae's upper stage engine, 0.005 a second for each of 12 readings, two a setting.
            WaterfallPlumeModulePlan Slow(string version, int settings, string rate, string node = "THROTTLECONTROLLER")
            {
                ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX", "version", version);
                m.AddNode(Node(node, "name", "throttle", "responseRateUp", rate));
                ConfigNode flame = Effect("flame");
                for (int i = 0; i < settings; i++)
                {
                    ConfigNode mod = Modifier("FLOATMODIFIER", "m" + i, "REPLACE", "Cylinder", "floatName", "_Brightness");
                    mod.SetValue("controllerName", "throttle", true);
                    mod.AddNode(Curve("floatCurve", "0 0 0 1", "1 1 1 0"));
                    flame.AddNode(mod);
                }
                m.AddNode(flame);
                return WaterfallPlumePlan.ParseModule(m, null, null);
            }
            Assert.Equal(1.0 / 0.06, WaterfallPlumePlan.GrowthSeconds(new[] { Slow("Initial", 6, "0.005") }, 1.0), 3);
            Assert.Equal(0.3 / 0.06, WaterfallPlumePlan.GrowthSeconds(new[] { Slow("Initial", 6, "0.005") }, 0.3), 3);
            Assert.Equal(1.0 / 0.005, WaterfallPlumePlan.GrowthSeconds(new[] { Slow("FixedRampRates", 6, "0.005") }, 1.0), 1);
            // The slowest module; an engine-on controller climbs to 1 at any throttle.
            Assert.Equal(1.0 / 0.06, WaterfallPlumePlan.GrowthSeconds(new[] { Slow("Initial", 1, "100"), Slow("Initial", 6, "0.005") }, 1.0), 3);
            Assert.Equal(2.0, WaterfallPlumePlan.GrowthSeconds(new[] { Slow("FixedRampRates", 1, "0.5", "ENGINEONOFFCONTROLLER") }, 0.3), 3);
            Assert.InRange(WaterfallPlumePlan.GrowthSeconds(new[] { Terrier() }, 1.0), 0.0, 1.0);
            Assert.Equal(0.0, WaterfallPlumePlan.GrowthSeconds(null, 1.0));
        }

        [Fact]
        public void IgnitionPlumeSeconds_OnlyOfAPlumeThatNothingElseDraws()
        {
            Assert.Equal(4f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { Flash(duration: "4") }));
            Assert.Equal(2f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { Flash(duration: "4"), Flash(duration: "2") }));
            Assert.Equal(0f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { Flash(throttle: true) }));
            Assert.Equal(0f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { Flash(eventName: "flameout") }));
            Assert.Equal(0f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { Terrier() }));
            Assert.Equal(0f, WaterfallPlumePlan.IgnitionPlumeSeconds(null));
        }

        // ----- thrusters -----

        private static WaterfallPlumeModulePlan ThrusterPlan()
        {
            ConfigNode m = Node("MODULE", "name", "ModuleWaterfallFX", "version", "FixedRampRates");
            m.AddNode(Node("CONTROLLER", "name", "rcs", "linkedTo", "rcs", "thrusterTransformName", "RCSthruster"));
            ConfigNode jet = Effect("jet");
            ConfigNode mod = Modifier("FLOATMODIFIER", "rcs", "REPLACE", "Cylinder", "floatName", "_Brightness");
            mod.AddNode(Curve("floatCurve", "0 0 0 1", "1 1 1 0"));
            jet.AddNode(mod);
            m.AddNode(jet);
            return WaterfallPlumePlan.ParseModule(m, null, null);
        }

        [Fact]
        public void AThrusterBlock_LightsTheRecordedNozzles()
        {
            var rcs = new RcsGhostInfo { currentPower = 0.25f, recordedNozzles = 4, activeNozzles = 4, nozzleMask = 0b0100 };
            WaterfallPlumeSet set = Build(ThrusterPlan(), rcs: rcs, nozzles: 4);
            WaterfallPlumeEval.Update(set, Frame());
            Assert.Equal(new[] { false, false, true, false }, set.instances.Select(i => i.visible));
            Near(1, Bright(set, 2));

            rcs.nozzleMask = 0b0001;
            WaterfallPlumeEval.Update(set, Frame());
            Assert.Equal(new[] { true, false, false, false }, set.instances.Select(i => i.visible));
        }

        [Theory]
        [InlineData(0f, 4, 4, 0, false, 0f)]
        [InlineData(0.25f, 4, 4, 0, false, 0.25f)]   // no mask: the mean on every nozzle
        [InlineData(0.25f, 9, 4, 0, false, 0.5625f)] // the variant leaves four of nine
        [InlineData(0.5f, 4, 4, 2, true, 1f)]
        [InlineData(0.5f, 4, 4, 2, false, 0f)]
        [InlineData(1f, 4, 4, 1, true, 1f)]
        public void ANozzlesValue_SpreadsTheRecordedMean(float power, int recorded, int active, int lit, bool isLit, float expected)
            => Near(expected, WaterfallPlumeEval.RcsNozzleValue(power, recorded, active, lit, isLit));

        // ----- leaving the screen -----

        [Fact]
        public void ASuppressedGhost_GoesDarkAndComesBackWhole()
        {
            var engine = new EngineGhostInfo { currentPower = 1f };
            WaterfallPlumeSet set = Build(Terrier(), engine);
            var state = new GhostPlaybackState { waterfallPlumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set }) };
            Assert.True(state.waterfallPlumes.hidden && state.waterfallPlumes.usesAir);
            WaterfallPlumeEval.Update(set, Frame());
            state.waterfallPlumes.hidden = false;

            GhostPlaybackLogic.HideWaterfallPlumes(state);
            Assert.True(set.snap && set.instances[0].hidden && !set.anyVisible);
            Assert.False(set.instances[0].intensity[0].drawn);

            WaterfallPlumeEval.Update(set, Frame(air: 1f));
            Assert.False(set.instances[0].hidden);
            Near(0.5, Bright(set));
            Near(2, Other(set, WaterfallDriveTarget.Scale).last.y);
        }

        [Fact]
        public void ANearOnlyEffect_IsLeftOutFarFromTheCamera()
        {
            WaterfallPlumeModulePlan plan = Terrier();
            plan.effects[0].nearOnly = true;
            WaterfallPlumeSet set = Build(plan, new EngineGhostInfo { currentPower = 1f });
            WaterfallPlumeEval.Update(set, Frame(distance: 5000));
            Assert.True(set.instances[0].hidden && !set.anyVisible);
            set.anyVisible = true;
            WaterfallPlumeEval.Update(set, Frame(distance: double.NaN));
            Assert.True(set.instances[0].visible);
            Near(1, Bright(set));
        }

        [Fact]
        public void ANewLoopCycle_StartsAtTheRecordedPower()
        {
            WaterfallPlumeSet set = Build(Terrier(), new EngineGhostInfo());
            set.snap = false;
            var state = new GhostPlaybackState { waterfallPlumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set }) };
            GhostPlaybackLogic.ResetForLoopCycle(state, 1);
            Assert.True(set.snap);
        }

        [Fact]
        public void TheModelObject_HasTheNameTheConfigsUse()
            => Assert.Equal("Waterfall/FX/fx-cylinder(Clone)",
                GhostVisualBuilder.WaterfallModelInstanceName("Waterfall/FX/fx-cylinder"));

        [Fact]
        public void AChainSeam_LeavesThePlumeWhereItWas()
        {
            var engine = new EngineGhostInfo();
            WaterfallPlumeModulePlan plan = Terrier();
            plan.controllers[1].responseRateUp = 1f;
            WaterfallPlumeSet set = Build(plan, engine);
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { { 1UL, engine } },
                waterfallPlumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set }),
            };
            WaterfallPlumeEval.Update(set, Frame());
            engine.currentPower = 1f;
            for (int i = 0; i < 10; i++) WaterfallPlumeEval.Update(set, Frame());
            Near(0.2, set.controllers[1].values[0]);

            GhostPlaybackLogic.ResetHandedOverNumbers(state);
            Assert.NotNull(state.waterfallPlumes);
            engine.currentPower = 1f;
            WaterfallPlumeEval.Update(set, Frame());
            Near(0.22, set.controllers[1].values[0]);
        }

        private static GhostPlaybackState PlumeGhost(EngineGhostInfo engine, out WaterfallPlumeSet set)
        {
            WaterfallPlumeModulePlan plan = Terrier();
            plan.controllers[1].responseRateUp = plan.controllers[1].responseRateDown = 1f;
            set = Build(plan, engine);
            GhostWaterfallPlumes plumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set });
            plumes.hidden = false;
            return new GhostPlaybackState { waterfallPlumes = plumes };
        }

        // The in-game check of a seam hand-over (lanes SGH-1, SGH-2) compares both plumes once their ramps are over.
        [Theory]
        [InlineData(0.6f)]
        [InlineData(0f)]
        public void TheSeamCheck_FindsAHandedOverPlumeLikeAFreshOne_OnceBothAreSettled(float powerAfterTheSeam)
        {
            var engine = new EngineGhostInfo { currentPower = 1f };
            GhostPlaybackState handed = PlumeGhost(engine, out WaterfallPlumeSet ranOn);
            for (int i = 0; i < 7; i++) WaterfallPlumeEval.Update(ranOn, Frame());
            engine.currentPower = powerAfterTheSeam;
            GhostPlaybackState built = PlumeGhost(new EngineGhostInfo { currentPower = powerAfterTheSeam }, out WaterfallPlumeSet fresh);
            WaterfallPlumeEval.Update(ranOn, Frame());
            WaterfallPlumeEval.Update(fresh, Frame());
            Near(0.98, Bright(ranOn));
            Near(powerAfterTheSeam, Bright(fresh));

            InGameTests.GhostPlumeSeamCheck.Align(handed, built);
            WaterfallPlumeEval.Update(ranOn, Frame());
            WaterfallPlumeEval.Update(fresh, Frame());
            Assert.Equal(Bright(fresh), Bright(ranOn));
            bool dark = powerAfterTheSeam == 0f;
            Assert.Equal(dark, InGameTests.GhostPlumeSeamCheck.IsDark(ranOn.instances[0]));
            Assert.Equal(dark, InGameTests.GhostPlumeSeamCheck.IsDark(fresh.instances[0]));
            if (!dark) Assert.Equal(Other(fresh, WaterfallDriveTarget.Float).last.x, Other(ranOn, WaterfallDriveTarget.Float).last.x);
        }

        [Fact]
        public void TheSeamCheck_NamesAPlumeThatReadsAnotherEngine()
        {
            GhostPlaybackState handed = PlumeGhost(new EngineGhostInfo { currentPower = 1f }, out WaterfallPlumeSet ranOn);
            GhostPlaybackState built = PlumeGhost(new EngineGhostInfo(), out WaterfallPlumeSet fresh);
            InGameTests.GhostPlumeSeamCheck.Align(handed, built);
            WaterfallPlumeEval.Update(ranOn, Frame());
            WaterfallPlumeEval.Update(fresh, Frame());
            Assert.False(InGameTests.GhostPlumeSeamCheck.IsDark(ranOn.instances[0]));
            Assert.True(InGameTests.GhostPlumeSeamCheck.IsDark(fresh.instances[0]));
        }

        [Theory]
        [InlineData(false, 0)]
        [InlineData(true, 1)]
        public void TheSeamCheck_NamesAPlumeThatJumpsAtTheSeam(bool startsAnew, int named)
        {
            var engine = new EngineGhostInfo { currentPower = 1f };
            GhostPlaybackState state = PlumeGhost(engine, out WaterfallPlumeSet set);
            WaterfallPlumeEval.Update(set, Frame());
            InGameTests.GhostPlumeSeamCheck.Inputs before = InGameTests.GhostPlumeSeamCheck.Read(state);
            Assert.Equal(1f, Assert.Single(before.values));
            engine.currentPower = 0f;
            if (startsAnew) GhostPlaybackLogic.SnapWaterfallPlumes(state);
            WaterfallPlumeEval.Update(set, Frame());
            var differences = new List<string>();
            InGameTests.GhostPlumeSeamCheck.CheckRunsOn(before, state, 0.02f, differences);
            Assert.Equal(named, differences.Count);
            InGameTests.GhostPlumeSeamCheck.CheckMoves(before, "seam", differences);
            Assert.Equal(named, differences.Count);

            // One that no frame moves any more, with its engine off.
            engine.currentPower = 1f;
            set.snap = true;
            WaterfallPlumeEval.Update(set, Frame());
            before = InGameTests.GhostPlumeSeamCheck.Read(state);
            InGameTests.GhostPlumeSeamCheck.CheckMoves(before, "seam", differences);
            Assert.Equal(named, differences.Count);
            engine.currentPower = 0f;
            InGameTests.GhostPlumeSeamCheck.CheckMoves(before, "seam", differences);
            Assert.Equal(++named, differences.Count);

            InGameTests.GhostPlumeSeamCheck.CheckRunsOn(before, new GhostPlaybackState(), 0.02f, differences);
            Assert.Equal(named + 1, differences.Count);
        }

        [Fact]
        public void AMeshNoIntensityDrives_IsStillDrivenWhileTheRestIsDark()
        {
            // The mesh stays on the screen, so a length or a colour that follows the throttle must
            // reach it at shutdown too.
            ConfigNode t = UpperTemplate();
            ConfigNode length = Modifier("SCALEMODIFIER", "throttle", "REPLACE", "Core");
            foreach (string axis in new[] { "xCurve", "yCurve", "zCurve" })
                length.AddNode(Curve(axis, "0 0 1 1", "1 1 1 1"));
            t.GetNodes("EFFECT")[0].AddNode(length);
            foreach (bool plain in new[] { true, false })
            {
                var engine = new EngineGhostInfo { currentPower = 1f };
                WaterfallPlumeSet set = Build(WaterfallPlumePlan.ParseModule(TerrierModule(), null, Library(t)), engine);
                set.instances[0].plain = plain;
                WaterfallPlumeEval.Update(set, Frame());
                WaterfallPlumeDrive core = set.instances[0].others.Single(d => d.plan.transformName == "Core");
                Near(1, core.last.x);
                engine.currentPower = 0f;
                for (int i = 0; i < 3; i++) WaterfallPlumeEval.Update(set, Frame());
                Assert.False(set.anyVisible);
                Near(plain ? 0 : 1, core.last.x);
            }
        }

        [Fact]
        public void TheControllers_ReadTheInfosOfTheirOwnModules()
        {
            var second = new EngineGhostInfo { partPersistentId = 7u, moduleIndex = 1 };
            WaterfallPlumeSet set = Build(Terrier());
            set.partPersistentId = 7u;
            set.controllers[1].engineModuleIndex = 1;
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    { FlightRecorder.EncodeEngineKey(7u, 0), new EngineGhostInfo() },
                    { FlightRecorder.EncodeEngineKey(7u, 1), second },
                },
                waterfallPlumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set }),
            };
            GhostPlaybackLogic.BindWaterfallPlumes(state);
            Assert.Same(second, set.controllers[1].engine);
        }

        [Theory]
        [InlineData(0f, false, 3750)]
        [InlineData(100f, false, 3675)]
        [InlineData(100f, true, 3676)]
        [InlineData(5000f, false, 3000)]
        [InlineData(-10f, false, 3750)]
        public void ANearerPlume_DrawsLater(float depth, bool alpha, int queue)
            => Assert.Equal(queue, WaterfallPlumeEval.DepthQueue(depth, alpha));
    }
}
