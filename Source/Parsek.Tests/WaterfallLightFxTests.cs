using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost lamp draws the Waterfall flare and beam a Waterfall light pack adds to the live
    /// part (todo GHOST-WATERFALL-LIGHT-FX-MISSING): the config parse, which effects are built,
    /// Waterfall's float integrator and the light / air drive bookkeeping. The material and
    /// renderer writes need live components (proven in flight, lane PP-4); these cells run with
    /// none.
    /// </summary>
    [Collection("Sequential")]
    public class WaterfallLightFxTests : IDisposable
    {
        public WaterfallLightFxTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // StockWaterfallEffects' Lights.cfg on spotLight1: two legacy controllers and a template.
        private static ConfigNode SweSpotlightModule()
        {
            var module = new ConfigNode("MODULE");
            module.AddValue("name", "ModuleWaterfallFX");
            module.AddValue("moduleID", "lightFX");
            var atmo = module.AddNode("CONTROLLER");
            atmo.AddValue("name", "atmosphereDepth");
            atmo.AddValue("linkedTo", "atmosphere_density");
            var light = module.AddNode("CONTROLLER");
            light.AddValue("name", "light");
            light.AddValue("lightName", "none");
            light.AddValue("linkedTo", "light");
            var template = module.AddNode("TEMPLATE");
            template.AddValue("templateName", "stock-spotlight-1");
            template.AddValue("overrideParentTransform", "spotlight");
            template.AddValue("position", "0,0,0.1");
            template.AddValue("rotation", "0,0,0");
            template.AddValue("scale", "1,1,1");
            return module;
        }

        private static ConfigNode FloatModifier(string controller, string transform, string mode,
            params string[] keys)
        {
            var m = new ConfigNode("FLOATMODIFIER");
            m.AddValue("name", "mod");
            m.AddValue("controllerName", controller);
            m.AddValue("transformName", transform);
            m.AddValue("combinationType", mode);
            m.AddValue("useRandomness", "False");
            m.AddValue("floatName", "_Brightness");
            var curve = m.AddNode("floatCurve");
            foreach (string k in keys) curve.AddValue("key", k);
            return m;
        }

        private static ConfigNode Effect(string name, string parent, string modelPath, string transform)
        {
            var e = new ConfigNode("EFFECT");
            e.AddValue("name", name);
            e.AddValue("parentName", parent);
            var model = e.AddNode("MODEL");
            model.AddValue("path", modelPath);
            model.AddValue("positionOffset", "0,0,0");
            model.AddValue("rotationOffset", "-90,0,0");
            model.AddValue("scaleOffset", "0.1,10,0.1");
            var mat = model.AddNode("MATERIAL");
            mat.AddValue("transform", transform);
            mat.AddValue("shader", "Waterfall/Additive (Dynamic)");
            var f = mat.AddNode("FLOAT");
            f.AddValue("floatName", "_Brightness");
            f.AddValue("value", "0.29");
            return e;
        }

        // StockWaterfallEffects' stock-spotlight-1 template: the beam reads the light and the air,
        // the flare the light only.
        private static ConfigNode SweSpotlightTemplate()
        {
            var t = new ConfigNode("EFFECTTEMPLATE");
            t.AddValue("templateName", "stock-spotlight-1");
            var beam = t.AddNode(Effect("lightFx", "Spot", "Waterfall/FX/fx-cylinder", "Cylinder"));
            beam.AddNode(FloatModifier("light", "Cylinder", "REPLACE", "0 0 0 0", "1 0.4 0 0"));
            beam.AddNode(FloatModifier("atmosphereDepth", "Cylinder", "MULTIPLY", "0 0 0 0", "1 0.4 0 0"));
            var beamColor = beam.AddNode("COLORLIGHTMODIFIER");
            beamColor.AddValue("transformName", "Cylinder");
            beamColor.AddValue("colorName", "_StartTint");
            beamColor.AddValue("colorBlend", "1");
            var flare = t.AddNode(Effect("lightFlare", "Spot", "Waterfall/FX/fx-billboard-generic-1", "Billboard"));
            flare.AddNode(FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 2"));
            var flareColor = flare.AddNode("COLORLIGHTMODIFIER");
            flareColor.AddValue("transformName", "Billboard");
            flareColor.AddValue("colorName", "_StartTint");
            flareColor.AddValue("colorBlend", "0.568");
            return t;
        }

        private static void Near(double expected, double actual)
            => Assert.InRange(actual, expected - 1e-4, expected + 1e-4);

        private static WaterfallLightFxPartPlan ParseSwe()
        {
            ConfigNode template = SweSpotlightTemplate();
            return WaterfallLightFxPlan.ParseModule(SweSpotlightModule(),
                n => n == "stock-spotlight-1" ? template : null);
        }

        [Fact]
        public void ParseControllers_LegacyAndNewFormat()
        {
            var module = new ConfigNode("MODULE");
            var a = module.AddNode("CONTROLLER");
            a.AddValue("name", "air");
            a.AddValue("linkedTo", "atmosphere_density");
            var t = module.AddNode("CONTROLLER");
            t.AddValue("name", "thr");
            var l = module.AddNode("LIGHTCONTROLLER");
            l.AddValue("name", "lamp");
            l.AddValue("lightName", "spotlight");
            var r = module.AddNode("RANDOMNESSCONTROLLER");
            r.AddValue("name", "rnd");
            module.AddNode("TEMPLATE");

            var c = WaterfallLightFxPlan.ParseControllers(module, out string lightName);
            Assert.Equal(4, c.Count);
            Assert.Equal(WaterfallControllerKind.AtmosphereDensity, c["air"]);
            Assert.Equal(WaterfallControllerKind.Other, c["thr"]);
            Assert.Equal(WaterfallControllerKind.Light, c["lamp"]);
            Assert.Equal(WaterfallControllerKind.Other, c["rnd"]);
            Assert.Equal("spotlight", lightName);
        }

        [Fact]
        public void ParseModule_SweSpotlight_BuildsTheBeamAndTheFlare()
        {
            WaterfallLightFxPartPlan plan = ParseSwe();
            Assert.Empty(plan.skipped);
            Assert.Equal("none", plan.lightControllerLightName);
            Assert.Equal(2, plan.effects.Count);

            WaterfallEffectPlan beam = plan.effects[0];
            Assert.Equal("lightFx", beam.name);
            Assert.Equal("spotlight", beam.parentName);
            Assert.True(beam.usesAir);
            Assert.Equal(new Vector3(0f, 0f, 0.1f), beam.templatePosition);
            Assert.Equal(Vector3.one, beam.templateScale);
            Assert.Equal(new Vector3(0.1f, 10f, 0.1f), beam.modelScale);
            Assert.Equal(new Vector3(-90f, 0f, 0f), beam.modelRotation);
            Assert.Single(beam.floatDrives);
            Assert.Equal(2, beam.floatDrives[0].steps.Count);
            Assert.True(beam.floatDrives[0].testIntensity);
            Assert.Single(beam.colorLights);
            Assert.Equal("Waterfall/Additive (Dynamic)", beam.materials[0].shaderName);

            WaterfallEffectPlan flare = plan.effects[1];
            Assert.Equal("lightFlare", flare.name);
            Assert.False(flare.usesAir);
            Near(0.568f, flare.colorLights[0].colorBlend);
        }

        [Fact]
        public void ParseModule_TemplateDefaults_AreWaterfalls()
        {
            ConfigNode module = SweSpotlightModule();
            ConfigNode template = module.GetNode("TEMPLATE");
            template.RemoveValue("position");
            template.RemoveValue("scale");
            ConfigNode library = SweSpotlightTemplate();
            WaterfallLightFxPartPlan plan = WaterfallLightFxPlan.ParseModule(module, n => library);
            Assert.Equal(Vector3.one, plan.effects[0].templatePosition);
            Assert.Equal(Vector3.zero, plan.effects[0].templateScale);
        }

        [Fact]
        public void ParseModule_ModuleEffect_HasIdentityTemplateOffsets()
        {
            ConfigNode module = SweSpotlightModule();
            module.RemoveNodes("TEMPLATE");
            var e = module.AddNode(Effect("glow", "spotlight", "Waterfall/FX/fx-billboard-generic-1", "Billboard"));
            e.AddNode(FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 1"));
            WaterfallLightFxPartPlan plan = WaterfallLightFxPlan.ParseModule(module, n => null);
            Assert.Single(plan.effects);
            Assert.Equal(Vector3.zero, plan.effects[0].templatePosition);
            Assert.Equal(Vector3.one, plan.effects[0].templateScale);
        }

        [Fact]
        public void ParseModule_NoLightController_BuildsNothing()
        {
            ConfigNode module = SweSpotlightModule();
            module.RemoveNodes("CONTROLLER");
            var thr = module.AddNode("CONTROLLER");
            thr.AddValue("name", "throttle");
            ConfigNode library = SweSpotlightTemplate();
            WaterfallLightFxPartPlan plan = WaterfallLightFxPlan.ParseModule(module, n => library);
            Assert.Empty(plan.effects);
            Assert.Contains(plan.skipped, s => s.Contains("no light controller"));
        }

        // The legacy Illuminator Mk2 (todo GHOST-WATERFALL-LEGACY-SPOTLIGHT2-UNBUILT): its
        // TEMPLATE sets no overrideParentTransform, so Waterfall reads the shared template
        // node's parentName as it stands when the part starts.
        private static ConfigNode NoOverrideModule()
        {
            ConfigNode module = SweSpotlightModule();
            module.GetNode("TEMPLATE").RemoveValue("overrideParentTransform");
            return module;
        }

        [Fact]
        public void ParseModule_StampsEachTemplateEffectsPlaceAndOverride()
        {
            ConfigNode library = SweSpotlightTemplate();
            WaterfallLightFxPartPlan over = WaterfallLightFxPlan.ParseModule(SweSpotlightModule(), n => library);
            Assert.Equal("stock-spotlight-1", over.effects[0].templateName);
            Assert.Equal(0, over.effects[0].templateEffectIndex);
            Assert.Equal(1, over.effects[1].templateEffectIndex);
            Assert.True(over.effects[0].parentOverridden);

            WaterfallLightFxPartPlan plain = WaterfallLightFxPlan.ParseModule(NoOverrideModule(), n => library);
            Assert.False(plain.effects[0].parentOverridden);
            Assert.Equal("Spot", plain.effects[0].parentName);

            ConfigNode module = SweSpotlightModule();
            module.RemoveNodes("TEMPLATE");
            var e = module.AddNode(Effect("glow", "spotlight", "Waterfall/FX/fx-billboard-generic-1", "Billboard"));
            e.AddNode(FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 1"));
            WaterfallEffectPlan own = WaterfallLightFxPlan.ParseModule(module, n => null).effects[0];
            Assert.Null(own.templateName);
            Assert.Equal(-1, own.templateEffectIndex);
        }

        [Fact]
        public void ResolveLiveParentName_NoOverride_ReadsTheSharedTemplateNodeNow()
        {
            ConfigNode library = SweSpotlightTemplate();
            WaterfallLightFxPartPlan plan = WaterfallLightFxPlan.ParseModule(NoOverrideModule(), n => library);
            Func<string, ConfigNode> find = n => n == "stock-spotlight-1" ? library : null;
            Assert.Equal("Spot", WaterfallLightFxPlan.ResolveLiveParentName(plan.effects[0], find));

            // A ground light's overrideParentTransform = spotlight, written into the shared node
            // by Waterfall when that part started.
            foreach (ConfigNode fx in library.GetNodes("EFFECT")) fx.SetValue("parentName", "spotlight");
            Assert.Equal("spotlight", WaterfallLightFxPlan.ResolveLiveParentName(plan.effects[0], find));
            Assert.Equal("spotlight", WaterfallLightFxPlan.ResolveLiveParentName(plan.effects[1], find));
            Assert.Equal("Spot", plan.effects[0].parentName);
        }

        [Fact]
        public void ResolveLiveParentName_OverriddenModuleOrMissing_KeepsThePlannedName()
        {
            ConfigNode library = SweSpotlightTemplate();
            WaterfallLightFxPartPlan over = WaterfallLightFxPlan.ParseModule(SweSpotlightModule(), n => library);
            foreach (ConfigNode fx in library.GetNodes("EFFECT")) fx.SetValue("parentName", "elsewhere");
            Assert.Equal("spotlight", WaterfallLightFxPlan.ResolveLiveParentName(over.effects[0], n => library));

            WaterfallLightFxPartPlan plain = WaterfallLightFxPlan.ParseModule(NoOverrideModule(), n => SweSpotlightTemplate());
            WaterfallEffectPlan beam = plain.effects[0];
            Assert.Equal("Spot", WaterfallLightFxPlan.ResolveLiveParentName(beam, n => null));
            Assert.Equal("Spot", WaterfallLightFxPlan.ResolveLiveParentName(beam, null));
            Assert.Equal("Spot", WaterfallLightFxPlan.ResolveLiveParentName(beam, n => new ConfigNode("EFFECTTEMPLATE")));
            ConfigNode blank = SweSpotlightTemplate();
            blank.GetNodes("EFFECT")[0].RemoveValue("parentName");
            Assert.Equal("Spot", WaterfallLightFxPlan.ResolveLiveParentName(beam, n => blank));
            Assert.Null(WaterfallLightFxPlan.ResolveLiveParentName(null, n => library));
        }

        [Fact]
        public void ParseModule_MissingTemplate_IsSkippedWithItsName()
        {
            WaterfallLightFxPartPlan plan = WaterfallLightFxPlan.ParseModule(SweSpotlightModule(), n => null);
            Assert.Empty(plan.effects);
            Assert.Contains(plan.skipped, s => s.Contains("stock-spotlight-1") && s.Contains("template library"));
        }

        [Theory]
        [InlineData("SCALEMODIFIER", "modifier SCALEMODIFIER not modelled")]
        [InlineData("COLORMODIFIER", "modifier COLORMODIFIER not modelled")]
        [InlineData("UVOFFSETMODIFIER", "modifier UVOFFSETMODIFIER not modelled")]
        public void ParseEffect_UnmodelledModifier_IsLeftOut(string node, string reason)
        {
            var controllers = new Dictionary<string, WaterfallControllerKind> { { "light", WaterfallControllerKind.Light } };
            ConfigNode e = Effect("lightFx", "spotlight", "Waterfall/FX/fx-cylinder", "Cylinder");
            e.AddNode(FloatModifier("light", "Cylinder", "REPLACE", "0 0", "1 1"));
            e.AddNode(node).AddValue("controllerName", "light");
            Assert.Null(WaterfallLightFxPlan.ParseEffect(e, controllers, null, out string skip));
            Assert.Equal("effect 'lightFx': " + reason, skip);
        }

        [Fact]
        public void ParseEffect_RefusesWhatNeedsWaterfallsRuntime()
        {
            var controllers = new Dictionary<string, WaterfallControllerKind>
            {
                { "light", WaterfallControllerKind.Light },
                { "throttle", WaterfallControllerKind.Other },
            };
            string skip;

            ConfigNode byThrottle = Effect("plume", "thrust", "Waterfall/FX/fx-cylinder", "Cylinder");
            byThrottle.AddNode(FloatModifier("light", "Cylinder", "REPLACE", "0 0", "1 1"));
            byThrottle.AddNode(FloatModifier("throttle", "Cylinder", "MULTIPLY", "0 0", "1 1"));
            Assert.Null(WaterfallLightFxPlan.ParseEffect(byThrottle, controllers, null, out skip));
            Assert.Contains("controller 'throttle' not modelled", skip);

            ConfigNode random = Effect("flare", "spot", "Waterfall/FX/fx-billboard-generic-1", "Billboard");
            ConfigNode mod = FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 1");
            mod.SetValue("useRandomness", "True");
            random.AddNode(mod);
            Assert.Null(WaterfallLightFxPlan.ParseEffect(random, controllers, null, out skip));
            Assert.Contains("randomness not modelled", skip);

            ConfigNode particles = Effect("sparks", "spot", "Waterfall/FX/fx-billboard-generic-1", "Billboard");
            particles.GetNode("MODEL").AddValue("asset", "sparks");
            particles.AddNode(FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 1"));
            Assert.Null(WaterfallLightFxPlan.ParseEffect(particles, controllers, null, out skip));
            Assert.Contains("particle asset", skip);

            ConfigNode unlit = Effect("glow", "spot", "Waterfall/FX/fx-billboard-generic-1", "Billboard");
            Assert.Null(WaterfallLightFxPlan.ParseEffect(unlit, controllers, null, out skip));
            Assert.Contains("not light-driven", skip);

            ConfigNode noParent = Effect("glow", "", "Waterfall/FX/fx-billboard-generic-1", "Billboard");
            Assert.Null(WaterfallLightFxPlan.ParseEffect(noParent, controllers, null, out skip));
            Assert.Contains("no parentName", skip);
        }

        [Fact]
        public void ParseEffect_ModifierOfAMissingController_IsIgnored()
        {
            // Waterfall never adds such a modifier to an integrator, so it does nothing.
            var controllers = new Dictionary<string, WaterfallControllerKind> { { "light", WaterfallControllerKind.Light } };
            ConfigNode e = Effect("flare", "spot", "Waterfall/FX/fx-billboard-generic-1", "Billboard");
            e.AddNode(FloatModifier("light", "Billboard", "REPLACE", "0 0", "1 2"));
            e.AddNode(FloatModifier("nobody", "Billboard", "MULTIPLY", "0 0", "1 0"));
            WaterfallEffectPlan plan = WaterfallLightFxPlan.ParseEffect(e, controllers, null, out _);
            Assert.NotNull(plan);
            Assert.Single(plan.floatDrives[0].steps);
        }

        [Fact]
        public void EvaluateCurve_ClampsAndInterpolatesLikeUnity()
        {
            var keys = WaterfallLightFxPlan.ParseCurve(CurveNode("1 0.4 0 0", "0 0 0 0"));
            Assert.Equal(0f, keys[0].time);
            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateCurve(keys, -1f));
            Assert.Equal(0.4f, WaterfallLightFxPlan.EvaluateCurve(keys, 5f));
            // Flat tangents: smoothstep, 0.5 at the middle.
            Near(0.2f, WaterfallLightFxPlan.EvaluateCurve(keys, 0.5f));
            Near(0.4f * (3f * 0.0625f - 2f * 0.015625f), WaterfallLightFxPlan.EvaluateCurve(keys, 0.25f));

            // Linear tangents (slope 1) reproduce the line.
            var linear = WaterfallLightFxPlan.ParseCurve(CurveNode("0 0 1 1", "1 1 1 1"));
            Near(0.3f, WaterfallLightFxPlan.EvaluateCurve(linear, 0.3f));

            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateCurve(new List<WaterfallCurveKey>(), 0.5f));
        }

        private static ConfigNode CurveNode(params string[] keys)
        {
            var n = new ConfigNode("floatCurve");
            foreach (string k in keys) n.AddValue("key", k);
            return n;
        }

        [Fact]
        public void EvaluateFloatDrive_SweBeamAndFlare()
        {
            WaterfallLightFxPartPlan plan = ParseSwe();
            List<WaterfallFloatStep> beam = plan.effects[0].floatDrives[0].steps;
            List<WaterfallFloatStep> flare = plan.effects[1].floatDrives[0].steps;

            Near(0.16f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, beam, 1f, 1f));
            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, beam, 1f, 0f));
            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, beam, 0f, 1f));
            Near(2f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, flare, 1f, 0f));
            Assert.Equal(0f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, flare, 0f, 0f));
            // No step keeps the material's own value.
            Assert.Equal(0.29f, WaterfallLightFxPlan.EvaluateFloatDrive(0.29f, null, 1f, 1f));
        }

        [Fact]
        public void EvaluateFloatDrive_CombinesInOrder()
        {
            var steps = new List<WaterfallFloatStep>
            {
                Step(WaterfallControllerKind.Light, WaterfallCombineMode.Add, 2f),
                Step(WaterfallControllerKind.Light, WaterfallCombineMode.Multiply, 3f),
                Step(WaterfallControllerKind.AtmosphereDensity, WaterfallCombineMode.Subtract, 1f),
            };
            Near((5f + 2f) * 3f - 1f, WaterfallLightFxPlan.EvaluateFloatDrive(5f, steps, 1f, 1f));
        }

        private static WaterfallFloatStep Step(WaterfallControllerKind kind, WaterfallCombineMode mode, float value)
            => new WaterfallFloatStep
            {
                kind = kind,
                mode = mode,
                curve = new List<WaterfallCurveKey> { new WaterfallCurveKey { time = 0f, value = value } },
            };

        [Fact]
        public void ShouldDrawRenderer_HidesATestIntensityBelowTheMinimum()
        {
            Assert.False(WaterfallLightFxPlan.ShouldDrawRenderer(true, 0.004f));
            Assert.True(WaterfallLightFxPlan.ShouldDrawRenderer(true, 0.005f));
            Assert.True(WaterfallLightFxPlan.ShouldDrawRenderer(false, 0f));
            Assert.True(WaterfallLightFxPlan.IsTestIntensityFloat("_Intensity"));
            Assert.False(WaterfallLightFxPlan.IsTestIntensityFloat("_Falloff"));
        }

        [Fact]
        public void ResolveInputs_MatchWaterfallsControllers()
        {
            Assert.Equal(0.6f, WaterfallLightFxPlan.ResolveLightInput(true, 0.6f, 1f, 1.5f));
            Assert.Equal(1.5f, WaterfallLightFxPlan.ResolveLightInput(false, 0f, 1f, 1.5f));
            Assert.Equal(0f, WaterfallLightFxPlan.ResolveAirInput(0.0));
            Assert.Equal(0f, WaterfallLightFxPlan.ResolveAirInput(-1.0));
            Assert.Equal(0f, WaterfallLightFxPlan.ResolveAirInput(double.NaN));
            Near(1f, WaterfallLightFxPlan.ResolveAirInput(1.0));
            Near((float)Math.Pow(0.25, 0.5128), WaterfallLightFxPlan.ResolveAirInput(0.25));
        }

        [Fact]
        public void BlendLightColor_IsWaterfallsBlendTowardWhite()
        {
            Color c = WaterfallLightFxPlan.BlendLightColor(new Color(1f, 0.5f, 0f, 1f), 0.5f);
            Near(1f, c.r);
            Near(0.75f, c.g);
            Near(0.5f, c.b);
            Near(1f, c.a);
        }

        [Fact]
        public void ParseValues_AreCultureInvariant()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal(new Vector3(0.1f, 10f, 0.1f), WaterfallLightFxPlan.ParseVector3("0.1,10,0.1", Vector3.zero));
                Near(0.568f, WaterfallLightFxPlan.ParseFloat("0.568", 0f));
                Assert.Equal(new Color(1f, 0.5f, 0.25f, 1f), WaterfallLightFxPlan.ParseColor("1,0.5,0.25", Color.black));
                Assert.Equal(Vector3.one, WaterfallLightFxPlan.ParseVector3("bad", Vector3.one));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        private static WaterfallLightFxSet SetWith(WaterfallLightFxPartPlan plan, bool usesAir)
        {
            var set = new WaterfallLightFxSet { usesAir = usesAir };
            foreach (WaterfallEffectPlan e in plan.effects)
                foreach (WaterfallFloatDrivePlan d in e.floatDrives)
                    set.drives.Add(new WaterfallLightFxDrive
                    {
                        property = d.floatName,
                        testIntensity = d.testIntensity,
                        initial = 0.29f,
                        steps = d.steps,
                    });
            return set;
        }

        [Fact]
        public void ApplyInputs_WritesOnlyWhatChanged()
        {
            WaterfallLightFxSet set = SetWith(ParseSwe(), true);

            // Built dark: both drives written once, both hidden.
            Assert.Equal(2, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 0f, 0f));
            Assert.All(set.drives, d => Assert.False(d.lastDrawn));
            Assert.Equal(0, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 0f, 0f));

            // Lit in vacuum: the flare draws, the beam stays at 0 and is not written again.
            Assert.Equal(1, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 1f, 0f));
            Assert.False(set.drives[0].lastDrawn);
            Assert.True(set.drives[1].lastDrawn);
            Near(2f, set.drives[1].lastValue);

            // Air arrives: only the beam changes.
            Assert.Equal(1, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 1f, 1f));
            Assert.True(set.drives[0].lastDrawn);
            Near(0.16f, set.drives[0].lastValue);

            // A move under the input epsilon is no work at all.
            Assert.Equal(0, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 0.999f, 1f));
            Assert.Equal(0, GhostPlaybackLogic.ApplyWaterfallLightFxInputs(null, 1f, 1f));
        }

        [Fact]
        public void ShouldReapply_AirOnlyMattersToAnAirReadingSet()
        {
            Assert.True(GhostPlaybackLogic.ShouldReapplyWaterfallLightFx(float.NaN, float.NaN, false, 0f, 0f));
            Assert.False(GhostPlaybackLogic.ShouldReapplyWaterfallLightFx(1f, 0f, false, 1f, 0.8f));
            Assert.True(GhostPlaybackLogic.ShouldReapplyWaterfallLightFx(1f, 0f, true, 1f, 0.8f));
            Assert.True(GhostPlaybackLogic.ShouldReapplyWaterfallLightFx(1f, 0f, false, 0.5f, 0f));
            Assert.False(GhostPlaybackLogic.ShouldReapplyWaterfallLightFx(1f, 0.5f, true, 1.001f, 0.501f));
        }

        [Fact]
        public void CountAirLightFx_CountsOnlyAirReadingLamps()
        {
            var infos = new List<LightGhostInfo>
            {
                new LightGhostInfo { waterfallFx = new WaterfallLightFxSet { usesAir = true } },
                new LightGhostInfo { waterfallFx = new WaterfallLightFxSet { usesAir = false } },
                new LightGhostInfo(),
                null,
            };
            Assert.Equal(1, GhostPlaybackLogic.CountWaterfallAirLightFx(infos));
            Assert.Equal(0, GhostPlaybackLogic.CountWaterfallAirLightFx(null));
        }

        [Fact]
        public void UpdateAir_GhostWithoutAirLamps_DoesNothing()
        {
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.UpdateWaterfallLightFxAir(state);
            GhostPlaybackLogic.UpdateWaterfallLightFxAir(null);
        }

        private static GhostPlaybackState StateWithWaterfallLamp(uint pid, out LightGhostInfo info)
        {
            var state = new GhostPlaybackState();
            info = new LightGhostInfo
            {
                partPersistentId = pid,
                lights = new List<Light>(),
                stockDriven = new List<bool>(),
                onIntensities = new List<float>(),
                brightenSpeed = 2.5f,
                dimSpeed = 2.5f,
                animationDim = true,
                waterfallFx = SetWith(ParseSwe(), true),
            };
            GhostPlaybackLogic.ApplyWaterfallLightFxInputs(info.waterfallFx, 0f, 0f);
            state.lightInfos = new Dictionary<uint, LightGhostInfo> { { pid, info } };
            return state;
        }

        [Fact]
        public void LampFade_DrivesTheFlareThroughTheLampsLevel()
        {
            var state = StateWithWaterfallLamp(5u, out LightGhostInfo info);
            GhostPlaybackLogic.ApplyLightPowerEventWithOutcomes(state, 5u, true, out _, out _, eventUT: 100.0);
            GhostPlaybackLogic.UpdateBlinkingLights(state, 100.4);
            Near(info.level, info.waterfallFx.appliedLight);
            Assert.True(info.waterfallFx.drives[1].lastDrawn);
            Assert.InRange(info.waterfallFx.drives[1].lastValue, 0.1f, 1.99f);

            GhostPlaybackLogic.UpdateBlinkingLights(state, 130.0);
            Assert.Equal(1f, info.waterfallFx.appliedLight);
            Near(2f, info.waterfallFx.drives[1].lastValue);
        }

        [Fact]
        public void LampSwitchedOffAtOnce_HidesTheFlare()
        {
            var state = StateWithWaterfallLamp(5u, out LightGhostInfo info);
            GhostPlaybackLogic.ApplyLightPowerEvent(state, 5u, true);
            GhostPlaybackLogic.UpdateBlinkingLights(state, 100.0);
            Assert.True(info.waterfallFx.drives[1].lastDrawn);
            GhostPlaybackLogic.ApplyLightPowerEvent(state, 5u, false);
            GhostPlaybackLogic.UpdateBlinkingLights(state, 100.0);
            Assert.Equal(0f, info.waterfallFx.appliedLight);
            Assert.False(info.waterfallFx.drives[1].lastDrawn);
        }

        [Fact]
        public void ControllerLightNotStockDriven_KeepsItsAuthoredIntensity()
        {
            var set = new WaterfallLightFxSet { controllerLightDriven = false, controllerLightAuthoredIntensity = 1.4f };
            Assert.Equal(1.4f, GhostPlaybackLogic.ResolveWaterfallLightInput(set, 0f));
            set.controllerLightDriven = true;
            Assert.Equal(0.5f, GhostPlaybackLogic.ResolveWaterfallLightInput(set, 0.5f));
        }

        [Fact]
        public void BuilderHelpers_MirrorWaterfall()
        {
            Assert.Equal("Waterfall_FX_lightFlare_0", GhostVisualBuilder.WaterfallFxObjectName("lightFlare", 0));
            Assert.True(GhostVisualBuilder.IsWaterfallFxObjectName("Waterfall_FX_lightFx_1"));
            Assert.False(GhostVisualBuilder.IsWaterfallFxObjectName("spotlight"));
            Assert.False(GhostVisualBuilder.IsWaterfallFxObjectName(null));
            Assert.Equal(Vector3.one, GhostVisualBuilder.WaterfallEffectBaseScale(new Vector3(2f, 4f, 0f), true));
            Vector3 world = GhostVisualBuilder.WaterfallEffectBaseScale(new Vector3(2f, 4f, 0f), false);
            Assert.Equal(new Vector3(0.5f, 0.25f, 1f), world);
            float seed = GhostVisualBuilder.WaterfallSeed(100000u, 0);
            Assert.InRange(seed, -1f, 1f);
            Assert.Equal(seed, GhostVisualBuilder.WaterfallSeed(100000u, 0));
            Assert.NotEqual(seed, GhostVisualBuilder.WaterfallSeed(100000u, 1));
        }

        private static GhostVisualBuilder.ScaledStep Step(float x, float y, float z, float turnX = 0f, float turnZ = 0f)
        {
            double hx = turnX * Math.PI / 360.0, hz = turnZ * Math.PI / 360.0;
            return new GhostVisualBuilder.ScaledStep
            {
                rotation = new Quaternion((float)Math.Sin(hx), 0f, 0f, (float)Math.Cos(hx))
                    * new Quaternion(0f, 0f, (float)Math.Sin(hz), (float)Math.Cos(hz)),
                scale = new Vector3(x, y, z),
            };
        }

        private static float? Uneven(params GhostVisualBuilder.ScaledStep[] chain)
            => GhostVisualBuilder.TryWaterfallUnevenBaseScale(
                new List<GhostVisualBuilder.ScaledStep>(chain), out float scale) ? scale : (float?)null;

        [Fact]
        public void AnUnevenParent_GetsTheScaleUnityLeavesOnAverage()
        {
            // Even or mirrored parents keep their plain inverse.
            Assert.Null(Uneven(Step(1f, 1f, 1f), Step(2f, 2f, 2f, 90f)));
            Assert.Null(Uneven(Step(-1f, 1f, 1f)));
            Assert.Null(Uneven(Step(2f, 0f, 1f)));
            // One stretched axis, whatever way it is turned: the mean of the three inverses.
            Assert.InRange(Uneven(Step(2f, 4f, 1f)).Value, 0.58332f, 0.58335f);
            Assert.InRange(Uneven(Step(1f, 1f, 1f, 37f, 20f), Step(2f, 4f, 1f, 90f)).Value, 0.58332f, 0.58335f);
            // Two stretches that cancel out behind a quarter turn: exactly the even inverse. A quarter
            // turn about X lays the child's Y on the parent's Z.
            Assert.InRange(Uneven(Step(100f, 400f, 200f), Step(10f, 5f, 2.5f, 90f)).Value, 0.000999f, 0.001001f);
            // Without the turn they do not cancel.
            Assert.False(Math.Abs(Uneven(Step(100f, 400f, 200f), Step(10f, 5f, 2.5f)).Value - 0.001f) < 1e-5f);
        }
    }
}
