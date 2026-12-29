using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>The kind of a Waterfall controller, as far as a ghost lamp can drive it.</summary>
    internal enum WaterfallControllerKind
    {
        /// <summary>Waterfall's LightController: the intensity of a Light on the part.</summary>
        Light,
        /// <summary>Waterfall's AtmosphereDensityController: <c>part.atmDensity ^ 0.5128</c>.</summary>
        AtmosphereDensity,
        /// <summary>Any other controller (throttle, random, mach, custom ...): not modelled.</summary>
        Other
    }

    /// <summary>Waterfall's <c>EffectModifierMode</c> (<c>combinationType</c>).</summary>
    internal enum WaterfallCombineMode
    {
        Replace,
        Add,
        Subtract,
        Multiply
    }

    /// <summary>One key of a Waterfall <c>FastFloatCurve</c> (identical to a Unity AnimationCurve).</summary>
    internal struct WaterfallCurveKey
    {
        public float time;
        public float value;
        public float inTangent;
        public float outTangent;
    }

    /// <summary>One modifier step of a float drive: controller value -> curve -> combine.</summary>
    internal sealed class WaterfallFloatStep
    {
        public WaterfallControllerKind kind;
        public WaterfallCombineMode mode;
        public List<WaterfallCurveKey> curve = new List<WaterfallCurveKey>();
    }

    /// <summary>
    /// One Waterfall float integrator: every FLOATMODIFIER of an effect on the same transform and
    /// float, in config order (Waterfall's <c>EffectFloatIntegrator</c>).
    /// </summary>
    internal sealed class WaterfallFloatDrivePlan
    {
        public string transformName;
        public string floatName;
        public bool testIntensity;
        public List<WaterfallFloatStep> steps = new List<WaterfallFloatStep>();
    }

    /// <summary>A COLORLIGHTMODIFIER: the material colour follows the part's light colour.</summary>
    internal sealed class WaterfallColorLightPlan
    {
        public string transformName;
        public string colorName;
        public float colorBlend;
    }

    /// <summary>A TEXTURE property of a Waterfall MATERIAL.</summary>
    internal sealed class WaterfallTexturePlan
    {
        public string slotName;
        public string texturePath;
        public Vector2 scale = Vector2.one;
        public Vector2 offset = Vector2.zero;
        /// <summary>The texture, once the build has found it.</summary>
        public Texture2D loaded;
    }

    /// <summary>A Waterfall MATERIAL: which renderer, which shader, which initial properties.</summary>
    internal sealed class WaterfallMaterialPlan
    {
        public string transformName = "";
        public string baseTransformName = "";
        public string shaderName;
        /// <summary>The shader, once the build has found it.</summary>
        public Shader shader;
        public bool randomizeSeed = true;
        public List<KeyValuePair<string, float>> floats = new List<KeyValuePair<string, float>>();
        public List<KeyValuePair<string, Color>> colors = new List<KeyValuePair<string, Color>>();
        public List<WaterfallTexturePlan> textures = new List<WaterfallTexturePlan>();
    }

    /// <summary>One Waterfall EFFECT a ghost lamp can draw, with its template's placement.</summary>
    internal sealed class WaterfallEffectPlan
    {
        public string name = "";
        public string parentName = "";
        /// <summary>The template this effect came from (null for a module EFFECT).</summary>
        public string templateName;
        /// <summary>Its EFFECT node's place in that template (-1 for a module EFFECT).</summary>
        public int templateEffectIndex = -1;
        /// <summary>Its TEMPLATE set <c>overrideParentTransform</c>.</summary>
        public bool parentOverridden;
        public string modelPath;
        public Vector3 modelPosition = Vector3.zero;
        public Vector3 modelRotation = Vector3.zero;
        public Vector3 modelScale = Vector3.one;
        public Vector3 templatePosition = Vector3.zero;
        public Vector3 templateRotation = Vector3.zero;
        public Vector3 templateScale = Vector3.one;
        public bool useRelativeScaling;
        public List<WaterfallMaterialPlan> materials = new List<WaterfallMaterialPlan>();
        public List<WaterfallFloatDrivePlan> floatDrives = new List<WaterfallFloatDrivePlan>();
        public List<WaterfallColorLightPlan> colorLights = new List<WaterfallColorLightPlan>();
        public bool usesAir;
    }

    /// <summary>Every light-driven Waterfall effect of one part, and why the rest were left out.</summary>
    internal sealed class WaterfallLightFxPartPlan
    {
        public List<WaterfallEffectPlan> effects = new List<WaterfallEffectPlan>();
        public List<string> skipped = new List<string>();
        /// <summary>The <c>lightName</c> of the first light controller ("" when none).</summary>
        public string lightControllerLightName = "";
    }

    /// <summary>
    /// Pure reading of a part's Waterfall light effects (todo GHOST-WATERFALL-LIGHT-FX-MISSING),
    /// transcribed from Waterfall's source (github.com/ChrisAdderley/Waterfall, master):
    /// <c>ModuleWaterfallFX.LoadControllers / LoadEffects</c>, <c>WaterfallEffectTemplate.Load</c>,
    /// <c>WaterfallEffect.Load</c>, <c>WaterfallModel.Load</c>, <c>WaterfallMaterial.Load</c>,
    /// <c>EffectFloatModifier</c> / <c>EffectColorFromLightModifier</c>, the float integrator's
    /// combine and <c>FastFloatCurve.Evaluate</c>. An effect is drawn on the ghost only when a
    /// light controller drives it and every modifier is one the ghost can evaluate without
    /// Waterfall's runtime: a float modifier on a light or atmosphere-density controller, or a
    /// colour-from-light modifier. Anything else leaves the effect out, named in
    /// <see cref="WaterfallLightFxPartPlan.skipped"/>. No Unity scene calls: ConfigNode and
    /// Unity value types only.
    /// </summary>
    internal static class WaterfallLightFxPlan
    {
        internal const string ModuleName = "ModuleWaterfallFX";
        internal const string TemplateLibraryNodeName = "EFFECTTEMPLATE";
        internal const string FloatModifierNodeName = "FLOATMODIFIER";
        internal const string ColorFromLightNodeName = "COLORLIGHTMODIFIER";

        /// <summary>Waterfall <c>Settings.AtmosphereDensityExponent</c> default.</summary>
        internal const double AtmosphereDensityExponent = 0.5128;

        /// <summary>Waterfall <c>Settings.MinimumEffectIntensity</c> default: below it a
        /// test-intensity float hides its renderer.</summary>
        internal const float MinimumEffectIntensity = 0.005f;

        /// <summary>Waterfall <c>WaterfallConstants.ShaderPropertyHideFloatNames</c>.</summary>
        internal static readonly string[] HideFloatNames = { "_Brightness", "_Intensity", "_Strength" };

        // Waterfall modifier node names the ghost does not model; an effect carrying one of
        // them is left out (named in the skip reason).
        private static readonly string[] UnmodelledModifierNodeNames =
        {
            "COLORMODIFIER", "UVOFFSETMODIFIER", "SCALEMODIFIER", "POSITIONMODIFIER",
            "ROTATIONMODIFIER", "LIGHTFLOATMODIFIER", "LIGHTCOLORMODIFIER",
            "PARTICLENUMERICMODIFIER", "PARTICLECOLORMODIFIER"
        };

        /// <summary>
        /// Waterfall <c>ModuleWaterfallFX.LoadControllers</c>: a legacy <c>CONTROLLER</c> node's
        /// kind comes from <c>linkedTo</c> (missing or unknown = throttle); a new-format node is
        /// named after its controller type, upper case. The first controller of a name wins.
        /// </summary>
        internal static Dictionary<string, WaterfallControllerKind> ParseControllers(
            ConfigNode module, out string firstLightName)
        {
            var controllers = new Dictionary<string, WaterfallControllerKind>(StringComparer.Ordinal);
            firstLightName = null;
            if (module == null) return controllers;
            for (int i = 0; i < module.nodes.Count; i++)
            {
                ConfigNode child = module.nodes[i];
                WaterfallControllerKind kind;
                if (!TryClassifyControllerNode(child, out kind)) continue;
                string name = child.GetValue("name") ?? "";
                if (controllers.ContainsKey(name)) continue;
                controllers[name] = kind;
                if (kind == WaterfallControllerKind.Light && firstLightName == null)
                    firstLightName = child.GetValue("lightName") ?? "";
            }
            return controllers;
        }

        /// <summary>Pure: the controller kind of one module child node, false when it is no controller.</summary>
        internal static bool TryClassifyControllerNode(ConfigNode node, out WaterfallControllerKind kind)
        {
            kind = WaterfallControllerKind.Other;
            if (node == null || string.IsNullOrEmpty(node.name)) return false;
            if (node.name == "CONTROLLER")
            {
                kind = ClassifyLegacyLinkedTo(node.GetValue("linkedTo"));
                return true;
            }
            if (node.name == "LIGHTCONTROLLER") { kind = WaterfallControllerKind.Light; return true; }
            if (node.name == "ATMOSPHEREDENSITYCONTROLLER")
            {
                kind = WaterfallControllerKind.AtmosphereDensity;
                return true;
            }
            // Every other Waterfall controller type's node name ends in CONTROLLER
            // (THROTTLECONTROLLER, RANDOMNESSCONTROLLER, ...).
            if (node.name.EndsWith("CONTROLLER", StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Waterfall <c>ControllersByLegacyControllerTypeIds</c>, reduced to the kinds a ghost lamp reads.</summary>
        internal static WaterfallControllerKind ClassifyLegacyLinkedTo(string linkedTo)
        {
            if (linkedTo == "light") return WaterfallControllerKind.Light;
            if (linkedTo == "atmosphere_density") return WaterfallControllerKind.AtmosphereDensity;
            return WaterfallControllerKind.Other;
        }

        /// <summary>
        /// Reads every light-driven effect of one ModuleWaterfallFX node: its own EFFECT nodes
        /// first, then each TEMPLATE's library effects (Waterfall's <c>LoadEffects</c> order).
        /// <paramref name="findTemplate"/> returns the EFFECTTEMPLATE node of a template name
        /// (null when the library lacks it).
        /// </summary>
        internal static WaterfallLightFxPartPlan ParseModule(
            ConfigNode module, Func<string, ConfigNode> findTemplate)
        {
            var plan = new WaterfallLightFxPartPlan();
            if (module == null) return plan;
            string firstLightName;
            Dictionary<string, WaterfallControllerKind> controllers = ParseControllers(module, out firstLightName);
            if (firstLightName == null)
            {
                plan.skipped.Add("module '" + (module.GetValue("moduleID") ?? "") + "': no light controller");
                return plan;
            }
            plan.lightControllerLightName = firstLightName;
            bool relative = ParseBool(module.GetValue("useRelativeScaling"), false);

            foreach (ConfigNode effectNode in module.GetNodes("EFFECT"))
                AddEffect(plan, effectNode, controllers, relative, null,
                    Vector3.zero, Vector3.zero, Vector3.one, null, -1);

            foreach (ConfigNode templateNode in module.GetNodes("TEMPLATE"))
            {
                string templateName = LastValue(templateNode, "templateName");
                ConfigNode library = string.IsNullOrEmpty(templateName) || findTemplate == null
                    ? null : findTemplate(templateName);
                if (library == null)
                {
                    plan.skipped.Add("template '" + templateName + "': not in the template library");
                    continue;
                }
                // WaterfallEffectTemplate.Load: position defaults to one, rotation and scale to zero.
                Vector3 position = ParseVector3(LastValue(templateNode, "position"), Vector3.one);
                Vector3 rotation = ParseVector3(LastValue(templateNode, "rotation"), Vector3.zero);
                Vector3 scale = ParseVector3(LastValue(templateNode, "scale"), Vector3.zero);
                string overrideParent = LastValue(templateNode, "overrideParentTransform");
                ConfigNode[] libraryEffects = library.GetNodes("EFFECT");
                for (int i = 0; i < libraryEffects.Length; i++)
                    AddEffect(plan, libraryEffects[i], controllers, relative, overrideParent,
                        position, rotation, scale, templateName, i);
            }
            return plan;
        }

        /// <summary>
        /// Pure: a value of a TEMPLATE node as Waterfall reads it. A config pack that copies a TEMPLATE
        /// (Module Manager's <c>+TEMPLATE</c>) leaves the first one's value in the copy and adds its own
        /// behind it, and <c>ConfigNode.LoadObjectFromConfig</c> goes through the values in order, so the
        /// last one counts (decompiled <c>ConfigNode.ReadObject</c>); <c>GetValue</c> returns the first.
        /// </summary>
        internal static string LastValue(ConfigNode node, string name)
        {
            string[] values = node?.GetValues(name);
            return values == null || values.Length == 0 ? null : values[values.Length - 1];
        }

        private static void AddEffect(
            WaterfallLightFxPartPlan plan, ConfigNode effectNode,
            Dictionary<string, WaterfallControllerKind> controllers, bool relative,
            string overrideParent, Vector3 templatePosition, Vector3 templateRotation, Vector3 templateScale,
            string templateName, int templateEffectIndex)
        {
            string skipReason;
            WaterfallEffectPlan effect = ParseEffect(effectNode, controllers, overrideParent, out skipReason);
            if (effect == null)
            {
                plan.skipped.Add(skipReason);
                return;
            }
            effect.templateName = templateName;
            effect.templateEffectIndex = templateEffectIndex;
            effect.parentOverridden = !string.IsNullOrEmpty(overrideParent);
            effect.useRelativeScaling = relative;
            effect.templatePosition = templatePosition;
            effect.templateRotation = templateRotation;
            effect.templateScale = templateScale;
            plan.effects.Add(effect);
        }

        /// <summary>
        /// Pure: the transform name Waterfall attaches an effect under when a part starts now.
        /// Waterfall shares each template's EFFECT node (the game database's own node) between
        /// every part that uses the template, and a part whose TEMPLATE sets
        /// <c>overrideParentTransform</c> writes that name into the shared node when it starts
        /// (decompiled <c>WaterfallEffect(WaterfallEffect, WaterfallEffectTemplate)</c>:
        /// <c>fx.savedNode.SetValue("parentName", ...)</c>). A part with no override then reads
        /// whatever name the last such part wrote, so the legacy Illuminator Mk2 started after a
        /// ground light attaches under its <c>spotlight</c>, a transform the Mk2 model lacks, and
        /// builds nothing until an Illuminator Mk2 v2 writes <c>Spot</c> back (todo
        /// GHOST-WATERFALL-LEGACY-SPOTLIGHT2-UNBUILT). The ghost takes the name a real part
        /// starting at its build would. An overridden or module effect, or a template the
        /// library lacks, keeps its planned name.
        /// </summary>
        internal static string ResolveLiveParentName(
            WaterfallEffectPlan effect, Func<string, ConfigNode> findTemplate)
        {
            if (effect == null) return null;
            if (effect.parentOverridden || string.IsNullOrEmpty(effect.templateName)
                || effect.templateEffectIndex < 0 || findTemplate == null)
                return effect.parentName;
            ConfigNode library = findTemplate(effect.templateName);
            if (library == null) return effect.parentName;
            ConfigNode[] nodes = library.GetNodes("EFFECT");
            if (effect.templateEffectIndex >= nodes.Length) return effect.parentName;
            string live = nodes[effect.templateEffectIndex]?.GetValue("parentName");
            return string.IsNullOrEmpty(live) ? effect.parentName : live;
        }

        /// <summary>
        /// Pure: one EFFECT node, or null with the reason it is left out. The ghost draws it only
        /// when a float modifier reads a light controller (a lamp's flare or beam) and nothing in
        /// it needs Waterfall's runtime (an unmodelled modifier, a controller other than light /
        /// atmosphere density, randomness, a model light, particles or a particle asset). A
        /// modifier naming a controller the module lacks does nothing in Waterfall (never joins
        /// an integrator) and is dropped here the same way.
        /// </summary>
        internal static WaterfallEffectPlan ParseEffect(
            ConfigNode effectNode, Dictionary<string, WaterfallControllerKind> controllers,
            string overrideParent, out string skipReason)
        {
            WaterfallEffectPlan effect = ParseEffectLook(effectNode, overrideParent, out skipReason);
            if (effect == null) return null;
            string label = "effect '" + effect.name + "': ";
            if (effectNode.GetNode("MODEL").HasNode("LIGHT")) { skipReason = label + "model LIGHT"; return null; }
            for (int i = 0; i < UnmodelledModifierNodeNames.Length; i++)
                if (effectNode.HasNode(UnmodelledModifierNodeNames[i]))
                {
                    skipReason = label + "modifier " + UnmodelledModifierNodeNames[i] + " not modelled";
                    return null;
                }

            bool lightDriven = false;
            foreach (ConfigNode modifier in effectNode.GetNodes(FloatModifierNodeName))
            {
                string reason;
                if (!TryAddFloatStep(effect, modifier, controllers, ref lightDriven, out reason))
                {
                    skipReason = label + reason;
                    return null;
                }
            }
            foreach (ConfigNode modifier in effectNode.GetNodes(ColorFromLightNodeName))
            {
                effect.colorLights.Add(new WaterfallColorLightPlan
                {
                    transformName = modifier.GetValue("transformName") ?? "",
                    colorName = modifier.GetValue("colorName") ?? "",
                    colorBlend = ParseFloat(modifier.GetValue("colorBlend"), 0f),
                });
            }
            if (!lightDriven) { skipReason = label + "not light-driven"; return null; }
            return effect;
        }

        /// <summary>
        /// Pure: an EFFECT node's place, model and materials, for a lamp and for an engine plume
        /// (<see cref="WaterfallPlumePlan"/>). Null with the reason when the ghost cannot draw it:
        /// no parent, no model, or a particle system (an asset bundle prefab or a model PARTICLE).
        /// </summary>
        internal static WaterfallEffectPlan ParseEffectLook(
            ConfigNode effectNode, string overrideParent, out string skipReason)
        {
            skipReason = null;
            string name = effectNode?.GetValue("name") ?? "";
            string label = "effect '" + name + "': ";
            string parentName = effectNode?.GetValue("parentName");
            if (!string.IsNullOrEmpty(overrideParent)) parentName = overrideParent;
            if (string.IsNullOrEmpty(parentName)) { skipReason = label + "no parentName"; return null; }
            ConfigNode model = effectNode.GetNode("MODEL");
            string modelPath = model?.GetValue("path");
            if (string.IsNullOrEmpty(modelPath)) { skipReason = label + "no MODEL path"; return null; }
            if (!string.IsNullOrEmpty(model.GetValue("asset"))) { skipReason = label + "particle asset"; return null; }
            if (model.HasNode("PARTICLE")) { skipReason = label + "model PARTICLE"; return null; }
            var effect = new WaterfallEffectPlan
            {
                name = name,
                parentName = parentName,
                modelPath = modelPath,
                modelPosition = ParseVector3(model.GetValue("positionOffset"), Vector3.zero),
                modelRotation = ParseVector3(model.GetValue("rotationOffset"), Vector3.zero),
                modelScale = ParseVector3(model.GetValue("scaleOffset"), Vector3.one),
            };
            foreach (ConfigNode materialNode in model.GetNodes("MATERIAL"))
                effect.materials.Add(ParseMaterial(materialNode));
            return effect;
        }

        private static bool TryAddFloatStep(
            WaterfallEffectPlan effect, ConfigNode modifier,
            Dictionary<string, WaterfallControllerKind> controllers, ref bool lightDriven, out string reason)
        {
            reason = null;
            string controllerName = modifier.GetValue("controllerName") ?? "";
            WaterfallControllerKind kind;
            if (controllers == null || !controllers.TryGetValue(controllerName, out kind))
                return true;
            if (kind == WaterfallControllerKind.Other)
            {
                reason = "controller '" + controllerName + "' not modelled";
                return false;
            }
            if (ParseBool(modifier.GetValue("useRandomness"), false))
            {
                reason = "randomness not modelled";
                return false;
            }
            string floatName = modifier.GetValue("floatName");
            if (string.IsNullOrEmpty(floatName)) return true;
            string transformName = modifier.GetValue("transformName") ?? "";
            WaterfallFloatDrivePlan drive = null;
            for (int i = 0; i < effect.floatDrives.Count && drive == null; i++)
                if (effect.floatDrives[i].transformName == transformName && effect.floatDrives[i].floatName == floatName)
                    drive = effect.floatDrives[i];
            if (drive == null)
            {
                drive = new WaterfallFloatDrivePlan
                {
                    transformName = transformName,
                    floatName = floatName,
                    testIntensity = IsTestIntensityFloat(floatName),
                };
                effect.floatDrives.Add(drive);
            }
            drive.steps.Add(new WaterfallFloatStep
            {
                kind = kind,
                mode = ParseCombineMode(modifier.GetValue("combinationType")),
                curve = ParseCurve(modifier.GetNode("floatCurve")),
            });
            if (kind == WaterfallControllerKind.Light) lightDriven = true;
            if (kind == WaterfallControllerKind.AtmosphereDensity) effect.usesAir = true;
            return true;
        }

        /// <summary>Waterfall <c>WaterfallMaterial.Load</c>.</summary>
        internal static WaterfallMaterialPlan ParseMaterial(ConfigNode node)
        {
            var material = new WaterfallMaterialPlan
            {
                transformName = node.GetValue("transform") ?? "",
                baseTransformName = node.GetValue("baseTransform") ?? "",
                shaderName = node.GetValue("shader"),
                randomizeSeed = ParseBool(node.GetValue("randomizeSeed"), true),
            };
            foreach (ConfigNode texture in node.GetNodes("TEXTURE"))
            {
                material.textures.Add(new WaterfallTexturePlan
                {
                    slotName = texture.GetValue("textureSlotName"),
                    texturePath = texture.GetValue("texturePath"),
                    scale = ParseVector2(texture.GetValue("textureScale"), Vector2.one),
                    offset = ParseVector2(texture.GetValue("textureOffset"), Vector2.zero),
                });
            }
            foreach (ConfigNode color in node.GetNodes("COLOR"))
                material.colors.Add(new KeyValuePair<string, Color>(
                    color.GetValue("colorName"), ParseColor(color.GetValue("colorValue"), Color.white)));
            foreach (ConfigNode f in node.GetNodes("FLOAT"))
                material.floats.Add(new KeyValuePair<string, float>(
                    f.GetValue("floatName"), ParseFloat(f.GetValue("value"), 0f)));
            return material;
        }

        /// <summary>Waterfall's float modifiers whose value hides the renderer below the minimum intensity.</summary>
        internal static bool IsTestIntensityFloat(string floatName)
        {
            for (int i = 0; i < HideFloatNames.Length; i++)
                if (HideFloatNames[i] == floatName) return true;
            return false;
        }

        /// <summary>Waterfall <c>TryGetEnum("combinationType", REPLACE)</c>.</summary>
        internal static WaterfallCombineMode ParseCombineMode(string raw)
        {
            switch (raw != null ? raw.Trim().ToUpperInvariant() : null)
            {
                case "ADD": return WaterfallCombineMode.Add;
                case "SUBTRACT": return WaterfallCombineMode.Subtract;
                case "MULTIPLY": return WaterfallCombineMode.Multiply;
                default: return WaterfallCombineMode.Replace;
            }
        }

        /// <summary>
        /// Waterfall <c>FastFloatCurve.Load</c>: each <c>key = time value [in out]</c>; a key with
        /// two values has flat tangents. Sorted by time, as its <c>Compile</c> does.
        /// </summary>
        internal static List<WaterfallCurveKey> ParseCurve(ConfigNode node)
        {
            var keys = new List<WaterfallCurveKey>();
            if (node == null) return keys;
            foreach (string raw in node.GetValues("key"))
            {
                string[] parts = raw.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                float t, v;
                if (!TryParseFloat(parts[0], out t) || !TryParseFloat(parts[1], out v)) continue;
                float tin = 0f, tout = 0f;
                if (parts.Length == 4)
                {
                    TryParseFloat(parts[2], out tin);
                    TryParseFloat(parts[3], out tout);
                }
                keys.Add(new WaterfallCurveKey { time = t, value = v, inTangent = tin, outTangent = tout });
            }
            keys.Sort((a, b) => a.time.CompareTo(b.time));
            return keys;
        }

        /// <summary>
        /// Stock <c>FloatCurve.Load</c> (decompiled): keys written with a time and a value alone go in
        /// through <c>AnimationCurve.AddKey(time, value)</c>, which smooths them, so two of them make a
        /// straight line. A curve that writes any tangent is read as it is.
        /// </summary>
        internal static List<WaterfallCurveKey> ParseStockCurve(ConfigNode node)
        {
            List<WaterfallCurveKey> keys = ParseCurve(node);
            if (keys.Count < 2) return keys;
            foreach (string raw in node.GetValues("key"))
                if (raw.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Length >= 4) return keys;
            var smooth = new List<WaterfallCurveKey>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                float before = i > 0 ? Slope(keys[i - 1], keys[i]) : Slope(keys[0], keys[1]);
                float after = i < keys.Count - 1 ? Slope(keys[i], keys[i + 1]) : before;
                WaterfallCurveKey key = keys[i];
                key.inTangent = key.outTangent = 0.5f * (before + after);
                smooth.Add(key);
            }
            return smooth;
        }

        private static float Slope(WaterfallCurveKey a, WaterfallCurveKey b)
            => b.time > a.time ? (b.value - a.value) / (b.time - a.time) : 0f;

        /// <summary>
        /// Waterfall <c>FastFloatCurve.Evaluate</c> (the same as a Unity AnimationCurve): clamped
        /// to the first and last key, cubic Hermite between keys with each key's tangents scaled
        /// by the segment length, an infinite tangent a step. No key is 0.
        /// </summary>
        internal static float EvaluateCurve(List<WaterfallCurveKey> keys, float time)
        {
            if (keys == null || keys.Count == 0) return 0f;
            if (float.IsNaN(time)) time = 0f;
            if (time <= keys[0].time) return keys[0].value;
            int last = keys.Count - 1;
            if (time >= keys[last].time) return keys[last].value;
            for (int i = 0; i < last; i++)
            {
                WaterfallCurveKey a = keys[i], b = keys[i + 1];
                if (time > b.time) continue;
                float dt = b.time - a.time;
                if (!(dt > 0f)) return b.value;
                if (float.IsInfinity(a.outTangent) || float.IsInfinity(b.inTangent)) return a.value;
                float s = (time - a.time) / dt;
                float s2 = s * s, s3 = s2 * s;
                return (2f * s3 - 3f * s2 + 1f) * a.value
                    + (s3 - 2f * s2 + s) * dt * a.outTangent
                    + (-2f * s3 + 3f * s2) * b.value
                    + (s3 - s2) * dt * b.inTangent;
            }
            return keys[last].value;
        }

        /// <summary>
        /// Waterfall's float integrator for one drive: from the material's initial value, each
        /// step combines its curve at its controller's value (light intensity or the atmosphere
        /// input), in config order.
        /// </summary>
        internal static float EvaluateFloatDrive(
            float initial, List<WaterfallFloatStep> steps, float lightInput, float airInput)
        {
            float value = initial;
            if (steps == null) return value;
            for (int i = 0; i < steps.Count; i++)
            {
                WaterfallFloatStep step = steps[i];
                float input = step.kind == WaterfallControllerKind.AtmosphereDensity ? airInput : lightInput;
                float m = EvaluateCurve(step.curve, input);
                switch (step.mode)
                {
                    case WaterfallCombineMode.Add: value += m; break;
                    case WaterfallCombineMode.Subtract: value -= m; break;
                    case WaterfallCombineMode.Multiply: value *= m; break;
                    default: value = m; break;
                }
            }
            return value;
        }

        /// <summary>Waterfall's test-intensity rule: a hide float below the minimum disables its renderer.</summary>
        internal static bool ShouldDrawRenderer(bool testIntensity, float value)
            => !testIntensity || value >= MinimumEffectIntensity;

        /// <summary>
        /// Waterfall <c>LightController</c> reads <c>Light.intensity</c>. A light stock ModuleLight
        /// drives sits at <paramref name="level"/> times its settled intensity (the ghost's fade
        /// level, 0 dark, 1 lit); any other light keeps the intensity its model authored.
        /// </summary>
        internal static float ResolveLightInput(bool stockDriven, float level, float settledIntensity, float authoredIntensity)
            => stockDriven ? level * settledIntensity : authoredIntensity;

        /// <summary>
        /// Waterfall <c>AtmosphereDensityController</c>: <c>part.atmDensity ^ 0.5128</c>; vacuum,
        /// an unknown or a negative density read 0.
        /// </summary>
        internal static float ResolveAirInput(double density)
        {
            if (!(density > 0.0) || double.IsInfinity(density)) return 0f;
            return (float)Math.Pow(density, AtmosphereDensityExponent);
        }

        /// <summary>Waterfall <c>EffectColorFromLightModifier.Apply</c>: <c>light * blend + white * (1 - blend)</c>.</summary>
        internal static Color BlendLightColor(Color light, float blend)
            => new Color(
                light.r * blend + (1f - blend),
                light.g * blend + (1f - blend),
                light.b * blend + (1f - blend),
                light.a * blend + (1f - blend));

        internal static bool ParseBool(string raw, bool fallback)
        {
            bool b;
            return raw != null && bool.TryParse(raw.Trim(), out b) ? b : fallback;
        }

        internal static float ParseFloat(string raw, float fallback)
        {
            float f;
            return TryParseFloat(raw, out f) ? f : fallback;
        }

        private static bool TryParseFloat(string raw, out float value)
        {
            value = 0f;
            return raw != null
                && float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static float[] ParseComponents(string raw, int min)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < min) return null;
            var values = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!TryParseFloat(parts[i], out values[i])) return null;
            return values;
        }

        /// <summary>KSP <c>ConfigNode.ParseVector3</c>: "x,y,z"; anything else the fallback.</summary>
        internal static Vector3 ParseVector3(string raw, Vector3 fallback)
        {
            float[] c = ParseComponents(raw, 3);
            return c != null ? new Vector3(c[0], c[1], c[2]) : fallback;
        }

        internal static Vector2 ParseVector2(string raw, Vector2 fallback)
        {
            float[] c = ParseComponents(raw, 2);
            return c != null ? new Vector2(c[0], c[1]) : fallback;
        }

        /// <summary>KSP <c>ConfigNode.ParseColor</c>: "r,g,b[,a]".</summary>
        internal static Color ParseColor(string raw, Color fallback)
        {
            float[] c = ParseComponents(raw, 3);
            if (c == null) return fallback;
            return new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f);
        }
    }
}
