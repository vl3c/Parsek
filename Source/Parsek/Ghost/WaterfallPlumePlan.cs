using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>What a Waterfall controller reads, as far as a ghost engine or thruster can say it.</summary>
    internal enum WaterfallPlumeInput
    {
        /// <summary>ThrottleController: the engine's throttle, moved at the config's response rates.</summary>
        Throttle,
        /// <summary>ThrustController: the engine's fuel flow share; the recorded throttle stands for it.</summary>
        Thrust,
        /// <summary>EngineOnOffController: 1 while the engine runs.</summary>
        EngineOn,
        /// <summary>EngineEventController: a curve played once at ignition or flameout.</summary>
        EngineEvent,
        /// <summary>A custom controller a part module of the engine sets (<see cref="PulseEnginePlan"/>).</summary>
        Pushed,
        /// <summary>A custom controller holding the seconds since the part's first ignition, up to 10
        /// (<see cref="WaterfallCustomInputs"/>).</summary>
        RunTime,
        /// <summary>A custom controller holding half the number of the first running engine of a list
        /// (<see cref="WaterfallCustomInputs"/>).</summary>
        EngineMode,
        /// <summary>RCSController: one value a thruster nozzle.</summary>
        Rcs,
        /// <summary>AtmosphereDensityController.</summary>
        Air,
        /// <summary>MachController.</summary>
        Mach,
        /// <summary>VelocityController in its surface mode: metres a second over the ground. Its orbit
        /// and vertical modes are not modelled.</summary>
        Speed,
        /// <summary>RandomnessController, plain or Perlin noise.</summary>
        Random,
        /// <summary>RemapController: another controller through a curve.</summary>
        Remap,
        /// <summary>Always 0. GimbalController: a ghost's nozzle swing is not read. Also a custom
        /// controller nothing sets.</summary>
        Rest,
        /// <summary>LightController: a lamp's module, built by the light effect path instead.</summary>
        Light,
        /// <summary>Anything else (custom, scalar): an effect that reads it is left out.</summary>
        Unmodelled
    }

    /// <summary>One controller of a ModuleWaterfallFX.</summary>
    internal sealed class WaterfallControllerPlan
    {
        public string name = "";
        public WaterfallPlumeInput input;
        public string engineId = "";
        /// <summary>EngineMode: the engines of the list, in order.</summary>
        public string[] engineIds;
        public string thrusterTransformName = "";
        public float responseRateUp = 100f;
        public float responseRateDown = 100f;
        /// <summary>EngineEvent: true for <c>ignition</c>, false for <c>flameout</c>.</summary>
        public bool onIgnition;
        public List<WaterfallCurveKey> curve;
        public float eventDuration = 1f;
        public bool perlin;
        public Vector2 range;
        public bool randomSeed = true;
        public float seed;
        public float scale = 1f;
        public float minimum;
        public float speed = 1f;
        public string sourceController = "";
        public int sourceIndex = -1;
        /// <summary>Waterfall's <c>referencingModifierCount</c>, which its version upgrade
        /// multiplies the response rates by.</summary>
        public int referencingModifiers;
    }

    /// <summary>What a drive writes.</summary>
    internal enum WaterfallDriveTarget { Position, Rotation, Scale, Color, Float, LightFloat, LightColor }

    /// <summary>One modifier: a controller's value through one curve a component, plus noise, combined
    /// with the value so far.</summary>
    internal sealed class WaterfallPlumeStep
    {
        public int controller;
        public WaterfallCombineMode mode;
        public List<WaterfallCurveKey>[] curves;
        /// <summary>The randomness controller added after the curve; -1 none.</summary>
        public int random = -1;
        public float randomScale = 1f;
    }

    /// <summary>Waterfall's integrator: every modifier of an effect on one transform and property.</summary>
    internal sealed class WaterfallPlumeDrivePlan
    {
        public WaterfallDriveTarget target;
        public string transformName = "";
        public string propertyName = "";
        public bool testIntensity;
        /// <summary>The drives of an effect that share a transform name share a group.</summary>
        public int group;
        public ulong mask;
        public bool hasRandom;
        public List<WaterfallPlumeStep> steps = new List<WaterfallPlumeStep>();
    }

    /// <summary>A Waterfall model LIGHT.</summary>
    internal sealed class WaterfallModelLightPlan
    {
        public string transformName = "";
        public string baseTransformName = "";
        public float intensity = 1f;
        public float range = 1f;
        public float angle;
        public Color color = Color.white;
        public LightType type = LightType.Point;
    }

    /// <summary>One Waterfall EFFECT of an engine or thruster plume.</summary>
    internal sealed class WaterfallPlumeEffectPlan
    {
        /// <summary>Its place, model and materials (the same reading a lamp's effect takes).</summary>
        public WaterfallEffectPlan look;
        public List<WaterfallModelLightPlan> lights = new List<WaterfallModelLightPlan>();
        public List<WaterfallPlumeDrivePlan> intensityDrives = new List<WaterfallPlumeDrivePlan>();
        public List<WaterfallPlumeDrivePlan> otherDrives = new List<WaterfallPlumeDrivePlan>();
        public int groups;
        public ulong mask;
        /// <summary>A heat shimmer or a point light: drawn only near the camera.</summary>
        public bool nearOnly;
    }

    /// <summary>One ModuleWaterfallFX of a part.</summary>
    internal sealed class WaterfallPlumeModulePlan
    {
        public string moduleId = "";
        public List<WaterfallControllerPlan> controllers = new List<WaterfallControllerPlan>();
        public List<WaterfallPlumeEffectPlan> effects = new List<WaterfallPlumeEffectPlan>();
        public List<string> skipped = new List<string>();
        /// <summary>How many of its TEMPLATE nodes name a template no config holds.</summary>
        public int missingTemplates;
        /// <summary>A lamp's module (a light controller): the light effect path builds it.</summary>
        public bool isLamp;
        public bool hasEngineInput;
        public bool hasRcsInput;
        public bool usesAir;
    }

    /// <summary>
    /// Pure reading of a part's Waterfall engine and thruster plumes (todo GHOST-WATERFALL-PLUMES),
    /// transcribed from the decompiled Waterfall 0.10 assembly: <c>ModuleWaterfallFX.LoadControllers /
    /// LoadEffects / UpgradeToCurrentVersion</c>, <c>WaterfallEffect.Load</c>, the
    /// <c>Effect*Modifier.Load</c> and <c>EffectIntegrator</c> types. The template, model and
    /// material readers are the lamp path's (<see cref="WaterfallLightFxPlan"/>). No Unity scene calls.
    /// </summary>
    internal static class WaterfallPlumePlan
    {
        /// <summary>Waterfall <c>Settings.MinimumLightIntensity</c> default.</summary>
        internal const float MinimumLightIntensity = 0.05f;

        private static readonly string[] XyzCurves = { "xCurve", "yCurve", "zCurve" };
        private static readonly string[] RgbaCurves = { "rCurve", "gCurve", "bCurve", "aCurve" };
        private static readonly string[] FloatCurves = { "floatCurve" };

        // Waterfall reads an effect's modifiers type by type in this order, whatever order the
        // config lists them in; an integrator combines its modifiers in the order they were read.
        private static readonly KeyValuePair<string, WaterfallDriveTarget>[] ModifierNodes =
        {
            new KeyValuePair<string, WaterfallDriveTarget>("POSITIONMODIFIER", WaterfallDriveTarget.Position),
            new KeyValuePair<string, WaterfallDriveTarget>("ROTATIONMODIFIER", WaterfallDriveTarget.Rotation),
            new KeyValuePair<string, WaterfallDriveTarget>("SCALEMODIFIER", WaterfallDriveTarget.Scale),
            new KeyValuePair<string, WaterfallDriveTarget>("COLORMODIFIER", WaterfallDriveTarget.Color),
            new KeyValuePair<string, WaterfallDriveTarget>("FLOATMODIFIER", WaterfallDriveTarget.Float),
            new KeyValuePair<string, WaterfallDriveTarget>("LIGHTFLOATMODIFIER", WaterfallDriveTarget.LightFloat),
            new KeyValuePair<string, WaterfallDriveTarget>("LIGHTCOLORMODIFIER", WaterfallDriveTarget.LightColor),
        };

        private static readonly string[] UnmodelledModifierNodes =
            { "UVOFFSETMODIFIER", "COLORLIGHTMODIFIER", "PARTICLENUMERICMODIFIER", "PARTICLECOLORMODIFIER" };

        // Waterfall EffectControllersMetadata: the legacy linkedTo ids ("custom" is read
        // by nothing recorded) and the new node names.
        private static readonly KeyValuePair<string, WaterfallPlumeInput>[] LegacyControllerInputs =
        {
            new KeyValuePair<string, WaterfallPlumeInput>("atmosphere_density", WaterfallPlumeInput.Air),
            new KeyValuePair<string, WaterfallPlumeInput>("custom", WaterfallPlumeInput.Unmodelled),
            new KeyValuePair<string, WaterfallPlumeInput>("gimbal", WaterfallPlumeInput.Rest),
            new KeyValuePair<string, WaterfallPlumeInput>("light", WaterfallPlumeInput.Light),
            new KeyValuePair<string, WaterfallPlumeInput>("mach", WaterfallPlumeInput.Mach),
            new KeyValuePair<string, WaterfallPlumeInput>("random", WaterfallPlumeInput.Random),
            new KeyValuePair<string, WaterfallPlumeInput>("rcs", WaterfallPlumeInput.Rcs),
            new KeyValuePair<string, WaterfallPlumeInput>("engineEvent", WaterfallPlumeInput.EngineEvent),
            new KeyValuePair<string, WaterfallPlumeInput>("thrust", WaterfallPlumeInput.Thrust),
            new KeyValuePair<string, WaterfallPlumeInput>("velocity", WaterfallPlumeInput.Speed),
        };

        private static readonly KeyValuePair<string, WaterfallPlumeInput>[] ControllerNodeInputs =
        {
            new KeyValuePair<string, WaterfallPlumeInput>("THROTTLECONTROLLER", WaterfallPlumeInput.Throttle),
            new KeyValuePair<string, WaterfallPlumeInput>("THRUSTCONTROLLER", WaterfallPlumeInput.Thrust),
            new KeyValuePair<string, WaterfallPlumeInput>("ENGINEONOFFCONTROLLER", WaterfallPlumeInput.EngineOn),
            new KeyValuePair<string, WaterfallPlumeInput>("ENGINEEVENTCONTROLLER", WaterfallPlumeInput.EngineEvent),
            new KeyValuePair<string, WaterfallPlumeInput>("RCSCONTROLLER", WaterfallPlumeInput.Rcs),
            new KeyValuePair<string, WaterfallPlumeInput>("ATMOSPHEREDENSITYCONTROLLER", WaterfallPlumeInput.Air),
            new KeyValuePair<string, WaterfallPlumeInput>("MACHCONTROLLER", WaterfallPlumeInput.Mach),
            new KeyValuePair<string, WaterfallPlumeInput>("VELOCITYCONTROLLER", WaterfallPlumeInput.Speed),
            new KeyValuePair<string, WaterfallPlumeInput>("RANDOMNESSCONTROLLER", WaterfallPlumeInput.Random),
            new KeyValuePair<string, WaterfallPlumeInput>("REMAPCONTROLLER", WaterfallPlumeInput.Remap),
            new KeyValuePair<string, WaterfallPlumeInput>("GIMBALCONTROLLER", WaterfallPlumeInput.Rest),
            new KeyValuePair<string, WaterfallPlumeInput>("LIGHTCONTROLLER", WaterfallPlumeInput.Light),
        };

        private static WaterfallPlumeInput InputNamed(KeyValuePair<string, WaterfallPlumeInput>[] table,
            string name, WaterfallPlumeInput fallback)
        {
            for (int i = 0; i < table.Length; i++)
                if (table[i].Key == name) return table[i].Value;
            return fallback;
        }

        /// <summary>The input a controller node reads. False for a node that is no controller.</summary>
        internal static bool TryClassifyController(ConfigNode node, out WaterfallPlumeInput input)
        {
            input = WaterfallPlumeInput.Unmodelled;
            if (node == null || string.IsNullOrEmpty(node.name)) return false;
            if (node.name == "CONTROLLER")
            {
                // An id Waterfall does not know, or none, is the throttle.
                input = InputNamed(LegacyControllerInputs, node.GetValue("linkedTo"), WaterfallPlumeInput.Throttle);
                return true;
            }
            input = InputNamed(ControllerNodeInputs, node.name, WaterfallPlumeInput.Unmodelled);
            return node.name.EndsWith("CONTROLLER", StringComparison.Ordinal);
        }

        internal static bool IsEngineInput(WaterfallPlumeInput input)
            => input == WaterfallPlumeInput.Throttle || input == WaterfallPlumeInput.Thrust
               || input == WaterfallPlumeInput.EngineOn || input == WaterfallPlumeInput.EngineEvent
               || input == WaterfallPlumeInput.Pushed || input == WaterfallPlumeInput.RunTime
               || input == WaterfallPlumeInput.EngineMode;

        /// <summary>A response rate that follows any step within one frame.</summary>
        private const float SetEachFrameRate = 1e6f;

        private static WaterfallControllerPlan ParseController(ConfigNode node, WaterfallPlumeInput input)
        {
            var c = new WaterfallControllerPlan
            {
                name = node.GetValue("name") ?? "unnamedController",
                input = input,
                engineId = node.GetValue("engineID") ?? "",
                thrusterTransformName = node.GetValue("thrusterTransformName") ?? "",
            };
            // A RemapController's rates default to 0 (no ramp); every other one's to 100.
            float defaultRate = input == WaterfallPlumeInput.Remap ? 0f : 100f;
            c.responseRateUp = WaterfallLightFxPlan.ParseFloat(node.GetValue("responseRateUp"), defaultRate);
            c.responseRateDown = WaterfallLightFxPlan.ParseFloat(node.GetValue("responseRateDown"), defaultRate);
            switch (input)
            {
                case WaterfallPlumeInput.Speed:
                    if (WaterfallLightFxPlan.ParseFloat(node.GetValue("mode"), 0f) != 0f)
                        c.input = WaterfallPlumeInput.Unmodelled;
                    break;
                case WaterfallPlumeInput.EngineEvent:
                    string eventName = node.GetValue("eventName");
                    c.onIgnition = eventName == "ignition";
                    if (!c.onIgnition && eventName != "flameout") c.input = WaterfallPlumeInput.Rest;
                    c.curve = WaterfallLightFxPlan.ParseCurve(node.GetNode("eventCurve"));
                    c.eventDuration = WaterfallLightFxPlan.ParseFloat(node.GetValue("eventDuration"), 1f);
                    break;
                case WaterfallPlumeInput.Random:
                    c.perlin = node.GetValue("noiseType") == "perlin";
                    c.range = WaterfallLightFxPlan.ParseVector2(node.GetValue("range"), Vector2.zero);
                    c.randomSeed = WaterfallLightFxPlan.ParseBool(node.GetValue("randomSeed"), true);
                    c.seed = WaterfallLightFxPlan.ParseFloat(node.GetValue("seed"), 0f);
                    c.scale = WaterfallLightFxPlan.ParseFloat(node.GetValue("scale"), 1f);
                    c.minimum = WaterfallLightFxPlan.ParseFloat(node.GetValue("minimum"), 0f);
                    c.speed = WaterfallLightFxPlan.ParseFloat(node.GetValue("speed"), 1f);
                    break;
                case WaterfallPlumeInput.Remap:
                    c.sourceController = node.GetValue("sourceController") ?? "";
                    c.curve = WaterfallLightFxPlan.ParseCurve(node.GetNode("mappingCurve"));
                    break;
            }
            return c;
        }

        /// <summary>
        /// Reads one ModuleWaterfallFX. <paramref name="switched"/> is the DATA node of a shown
        /// B9PartSwitch subtype (null without one): its TEMPLATE or EFFECT nodes replace the
        /// module's own of that kind, as <c>ModuleWaterfallFX.OnLoad</c> has it.
        /// <paramref name="pushed"/> names the custom controllers an engine's own module sets, each
        /// with that engine's id; <paramref name="custom"/> answers for the part's other ones, null when
        /// it is not known who sets them; <paramref name="throttles"/> those a module sets to the plain
        /// throttle of the engine named (<see cref="EngineModeClusterPlan"/>).
        /// </summary>
        internal static WaterfallPlumeModulePlan ParseModule(
            ConfigNode module, ConfigNode switched, Func<string, ConfigNode> findTemplate,
            IDictionary<string, string> pushed = null, WaterfallCustomInputs custom = null, bool firstModule = true,
            IDictionary<string, string> throttles = null)
        {
            var plan = new WaterfallPlumeModulePlan();
            if (module == null) return plan;
            plan.moduleId = module.GetValue("moduleID") ?? "";
            for (int i = 0; i < module.nodes.Count; i++)
            {
                if (!TryClassifyController(module.nodes[i], out WaterfallPlumeInput input)) continue;
                WaterfallControllerPlan c = ParseController(module.nodes[i], input);
                if (input == WaterfallPlumeInput.Unmodelled && pushed != null
                    && pushed.TryGetValue(c.name, out string engineId))
                {
                    c.input = WaterfallPlumeInput.Pushed;
                    c.engineId = engineId;
                }
                else if (input == WaterfallPlumeInput.Unmodelled && throttles != null
                    && throttles.TryGetValue(c.name, out engineId))
                {
                    // Set each frame, so it has no ramp: the config's rates are read by nothing.
                    c.input = WaterfallPlumeInput.Throttle;
                    c.engineId = engineId;
                    c.responseRateUp = c.responseRateDown = SetEachFrameRate;
                }
                else if (input == WaterfallPlumeInput.Unmodelled && custom != null
                    && WaterfallCustomInputs.IsCustom(module.nodes[i]))
                {
                    custom.Resolve(c, firstModule);
                }
                if (IndexOf(plan.controllers, c.name) >= 0) continue;
                plan.controllers.Add(c);
                plan.isLamp |= input == WaterfallPlumeInput.Light;
            }
            if (plan.isLamp) return plan;
            if (plan.controllers.Count > 64)
            {
                plan.skipped.Add("module '" + plan.moduleId + "': more than 64 controllers");
                return plan;
            }
            for (int i = 0; i < plan.controllers.Count; i++)
                if (plan.controllers[i].input == WaterfallPlumeInput.Remap)
                    plan.controllers[i].sourceIndex = IndexOf(plan.controllers, plan.controllers[i].sourceController);

            bool relative = WaterfallLightFxPlan.ParseBool(module.GetValue("useRelativeScaling"), false);
            ConfigNode effectsFrom = switched != null && switched.HasNode("EFFECT") ? switched : module;
            ConfigNode templatesFrom = switched != null && switched.HasNode("TEMPLATE") ? switched : module;
            foreach (ConfigNode effectNode in effectsFrom.GetNodes("EFFECT"))
                AddEffect(plan, effectNode, null, relative, null, -1);
            foreach (ConfigNode templateNode in templatesFrom.GetNodes("TEMPLATE"))
            {
                string templateName = WaterfallLightFxPlan.LastValue(templateNode, "templateName");
                ConfigNode library = string.IsNullOrEmpty(templateName) || findTemplate == null
                    ? null : findTemplate(templateName);
                if (library == null)
                {
                    plan.missingTemplates++;
                    plan.skipped.Add("template '" + templateName + "': not in the template library");
                    continue;
                }
                ConfigNode[] effects = library.GetNodes("EFFECT");
                for (int i = 0; i < effects.Length; i++)
                    AddEffect(plan, effects[i], templateNode, relative, templateName, i);
            }
            if (!module.HasValue("version") || module.GetValue("version") == "Initial")
                UpgradeInitialVersion(plan.controllers);
            for (int e = 0; e < plan.effects.Count; e++)
                for (int c = 0; c < plan.controllers.Count; c++)
                {
                    if ((plan.effects[e].mask & (1UL << c)) == 0) continue;
                    WaterfallPlumeInput input = SourceInput(plan.controllers, c);
                    plan.hasEngineInput |= IsEngineInput(input);
                    plan.hasRcsInput |= input == WaterfallPlumeInput.Rcs;
                    plan.usesAir |= input == WaterfallPlumeInput.Air || input == WaterfallPlumeInput.Mach;
                }
            return plan;
        }

        /// <summary>
        /// Whether a module draws nothing in the game either: every effect it names comes from a
        /// template that is not installed (KIU Pack's separation motors ask for
        /// <c>lemon-srb-sep</c>, which no mod of the pack ships). A module left without effects for
        /// a reason of ours (an effect type the ghost does not model) is not one.
        /// </summary>
        internal static bool DrawsNothingInGame(WaterfallPlumeModulePlan plan)
            => plan != null && !plan.isLamp && plan.effects.Count == 0
                && plan.missingTemplates > 0 && plan.skipped.Count == plan.missingTemplates;

        /// <summary>
        /// The engine and RCS modules whose only Waterfall modules draw nothing in the game
        /// (<see cref="DrawsNothingInGame"/>): the ghost gives them no stand-in flame.
        /// <paramref name="drawing"/> are the part's modules with effects; an engine one of them
        /// reads is left out.
        /// </summary>
        internal static void CollectFlamelessModules(
            List<WaterfallPlumeModulePlan> empty, List<WaterfallPlumeModulePlan> drawing,
            Func<string, int> engineIndex, Func<string, int> rcsIndex,
            HashSet<int> engines, HashSet<int> rcs)
        {
            for (int i = 0; i < empty.Count; i++) ForEachReadModule(empty[i], engineIndex, rcsIndex, engines, rcs, true);
            for (int i = 0; i < drawing.Count; i++) ForEachReadModule(drawing[i], engineIndex, rcsIndex, engines, rcs, false);
        }

        private static void ForEachReadModule(WaterfallPlumeModulePlan plan,
            Func<string, int> engineIndex, Func<string, int> rcsIndex,
            HashSet<int> engines, HashSet<int> rcs, bool add)
        {
            for (int c = 0; c < plan.controllers.Count; c++)
            {
                WaterfallControllerPlan p = plan.controllers[c];
                HashSet<int> set = IsEngineInput(p.input) ? engines
                    : p.input == WaterfallPlumeInput.Rcs ? rcs : null;
                if (set == null) continue;
                int index = set == engines ? engineIndex(p.engineId) : rcsIndex(p.thrusterTransformName);
                if (index < 0) continue;
                if (add) set.Add(index);
                else set.Remove(index);
            }
        }

        /// <summary>What a controller reads in the end: a remap's own source.</summary>
        internal static WaterfallPlumeInput SourceInput(List<WaterfallControllerPlan> controllers, int index)
        {
            for (int hops = 0; hops <= controllers.Count; hops++)
            {
                if (index < 0) return WaterfallPlumeInput.Rest;
                if (controllers[index].input != WaterfallPlumeInput.Remap) return controllers[index].input;
                index = controllers[index].sourceIndex;
            }
            return WaterfallPlumeInput.Unmodelled;
        }

        /// <summary>
        /// How long an engine's plume shows when an ignition curve alone draws it (Avalanche's
        /// separation motors, Starship Expansion Project's hot staging ring by its running
        /// time): the shortest curve; 0 when any of its effects follows the engine's power.
        /// </summary>
        internal static float IgnitionPlumeSeconds(IList<WaterfallPlumeModulePlan> plans)
        {
            float shortest = 0f;
            for (int p = 0; plans != null && p < plans.Count; p++)
                foreach (WaterfallPlumeEffectPlan effect in plans[p].effects)
                {
                    float seconds = 0f;
                    for (int c = 0; c < plans[p].controllers.Count; c++)
                    {
                        if ((effect.mask & (1UL << c)) == 0UL) continue;
                        WaterfallPlumeInput input = SourceInput(plans[p].controllers, c);
                        if (input == WaterfallPlumeInput.EngineEvent && plans[p].controllers[c].onIgnition)
                            seconds = plans[p].controllers[c].eventDuration;
                        else if (input == WaterfallPlumeInput.RunTime)
                            seconds = LastKeySeconds(effect, c);
                        else if (IsEngineInput(input)) return 0f;
                    }
                    if (seconds > 0f && (shortest == 0f || seconds < shortest)) shortest = seconds;
                }
            return shortest;
        }

        /// <summary>
        /// How long after an ignition an engine's plume still grows because Waterfall itself moves
        /// slowly (Pasiphae's upper stage engine): the longest climb from 0 to
        /// <paramref name="throttle"/> of a throttle controller, or from 0 to 1 of an engine-on one.
        /// </summary>
        internal static double GrowthSeconds(IList<WaterfallPlumeModulePlan> plans, double throttle)
        {
            double longest = 0.0;
            for (int p = 0; plans != null && p < plans.Count; p++)
                foreach (WaterfallControllerPlan c in plans[p].controllers)
                {
                    if (!(c.responseRateUp > 0f)) continue;
                    double climb = c.input == WaterfallPlumeInput.Throttle ? throttle
                        : c.input == WaterfallPlumeInput.EngineOn ? 1.0 : 0.0;
                    longest = Math.Max(longest, climb / c.responseRateUp);
                }
            return longest;
        }

        // Where the brightness curves over a controller end.
        private static float LastKeySeconds(WaterfallPlumeEffectPlan effect, int controller)
        {
            float last = 0f;
            foreach (WaterfallPlumeDrivePlan drive in effect.intensityDrives)
                foreach (WaterfallPlumeStep step in drive.steps)
                    for (int i = 0; step.controller == controller && step.curves != null && i < step.curves.Length; i++)
                        if (step.curves[i] != null && step.curves[i].Count > 0)
                            last = Math.Max(last, step.curves[i][step.curves[i].Count - 1].time);
            return last;
        }

        /// <summary>
        /// Waterfall's <c>UpgradeToCurrentVersion</c> of a config that states no version (nearly
        /// every one): the old build moved a throttle once a modifier that read it, so its response
        /// rates are multiplied by that count and an engine event's time divided by it.
        /// </summary>
        internal static void UpgradeInitialVersion(List<WaterfallControllerPlan> controllers)
        {
            for (int i = 0; i < controllers.Count; i++)
            {
                WaterfallControllerPlan c = controllers[i];
                int count = Math.Max(1, c.referencingModifiers);
                if (c.input == WaterfallPlumeInput.Throttle || c.input == WaterfallPlumeInput.Rcs)
                {
                    c.responseRateUp *= count;
                    c.responseRateDown *= count;
                }
                else if (c.input == WaterfallPlumeInput.EngineEvent)
                {
                    c.eventDuration /= count;
                    for (int k = 0; k < c.curve.Count; k++)
                    {
                        WaterfallCurveKey key = c.curve[k];
                        key.time /= count;
                        key.inTangent *= count;
                        key.outTangent *= count;
                        c.curve[k] = key;
                    }
                }
            }
        }

        private static int IndexOf(List<WaterfallControllerPlan> controllers, string name)
        {
            for (int i = 0; i < controllers.Count; i++)
                if (controllers[i].name == name) return i;
            return -1;
        }

        private static void AddEffect(WaterfallPlumeModulePlan plan, ConfigNode node, ConfigNode templateNode,
            bool relative, string templateName, int templateEffectIndex)
        {
            // Counted before the skip decisions: Waterfall counts every modifier of every effect.
            CountReferences(plan.controllers, node);
            string overrideParent = WaterfallLightFxPlan.LastValue(templateNode, "overrideParentTransform");
            WaterfallPlumeEffectPlan effect = ParseEffect(node, plan.controllers, overrideParent, out string reason);
            if (effect == null)
            {
                plan.skipped.Add(reason);
                return;
            }
            WaterfallEffectPlan look = effect.look;
            look.useRelativeScaling = relative;
            look.templateName = templateName;
            look.templateEffectIndex = templateEffectIndex;
            look.parentOverridden = !string.IsNullOrEmpty(overrideParent);
            if (templateNode != null)
            {
                // WaterfallEffectTemplate.Load: position defaults to one, rotation and scale to zero.
                look.templatePosition = WaterfallLightFxPlan.ParseVector3(WaterfallLightFxPlan.LastValue(templateNode, "position"), Vector3.one);
                look.templateRotation = WaterfallLightFxPlan.ParseVector3(WaterfallLightFxPlan.LastValue(templateNode, "rotation"), Vector3.zero);
                look.templateScale = WaterfallLightFxPlan.ParseVector3(WaterfallLightFxPlan.LastValue(templateNode, "scale"), Vector3.zero);
            }
            plan.effects.Add(effect);
        }

        // EffectModifier.Init counts the controller and, whenever a controller of the randomness
        // name exists (used or not), that one; joining an integrator counts the controller again.
        private static void CountReferences(List<WaterfallControllerPlan> controllers, ConfigNode effectNode)
        {
            for (int i = 0; effectNode != null && i < effectNode.nodes.Count; i++)
            {
                ConfigNode modifier = effectNode.nodes[i];
                if (modifier.name == null || !modifier.name.EndsWith("MODIFIER", StringComparison.Ordinal)) continue;
                int c = IndexOf(controllers, modifier.GetValue("controllerName") ?? "");
                bool direct = modifier.name == "UVOFFSETMODIFIER" || modifier.name == "COLORLIGHTMODIFIER";
                if (c >= 0) controllers[c].referencingModifiers += direct ? 1 : 2;
                int r = IndexOf(controllers, modifier.GetValue("randomnessController") ?? "RandomnessController");
                if (r >= 0) controllers[r].referencingModifiers++;
            }
        }

        /// <summary>One EFFECT node, or null with the reason it is left out of the ghost's plume.</summary>
        internal static WaterfallPlumeEffectPlan ParseEffect(ConfigNode node,
            List<WaterfallControllerPlan> controllers, string overrideParent, out string skipReason)
        {
            WaterfallEffectPlan look = WaterfallLightFxPlan.ParseEffectLook(node, overrideParent, out skipReason);
            if (look == null) return null;
            string label = "effect '" + look.name + "': ";
            for (int i = 0; i < UnmodelledModifierNodes.Length; i++)
                if (node.HasNode(UnmodelledModifierNodes[i]))
                {
                    skipReason = label + "modifier " + UnmodelledModifierNodes[i] + " not modelled";
                    return null;
                }

            var effect = new WaterfallPlumeEffectPlan { look = look };
            foreach (ConfigNode light in node.GetNode("MODEL").GetNodes("LIGHT"))
                effect.lights.Add(ParseModelLight(light));
            effect.nearOnly = look.materials.Count == 0 ? effect.lights.Count > 0 : AllDistortion(look.materials);

            var groups = new List<string>();
            for (int k = 0; k < ModifierNodes.Length; k++)
                foreach (ConfigNode modifier in node.GetNodes(ModifierNodes[k].Key))
                    if (!TryAddStep(effect, groups, modifier, ModifierNodes[k].Value, controllers, out string reason))
                    {
                        skipReason = label + reason;
                        return null;
                    }
            effect.groups = groups.Count;
            for (int d = 0; d < effect.intensityDrives.Count; d++) effect.mask |= effect.intensityDrives[d].mask;
            for (int d = 0; d < effect.otherDrives.Count; d++) effect.mask |= effect.otherDrives[d].mask;
            return effect;
        }

        private static bool AllDistortion(List<WaterfallMaterialPlan> materials)
        {
            for (int i = 0; i < materials.Count; i++)
                if (materials[i].shaderName == null
                    || materials[i].shaderName.IndexOf("Distortion", StringComparison.Ordinal) < 0)
                    return false;
            return true;
        }

        private static bool TryAddStep(WaterfallPlumeEffectPlan effect, List<string> groups, ConfigNode modifier,
            WaterfallDriveTarget target, List<WaterfallControllerPlan> controllers, out string reason)
        {
            reason = null;
            string controllerName = modifier.GetValue("controllerName") ?? "";
            int controller = IndexOf(controllers, controllerName);
            // A modifier whose controller the module lacks never joins an integrator.
            if (controller < 0) return true;
            if (SourceInput(controllers, controller) == WaterfallPlumeInput.Unmodelled)
            {
                reason = "controller '" + controllerName + "' not modelled";
                return false;
            }
            string property = "";
            string[] curveNames = XyzCurves;
            if (target == WaterfallDriveTarget.Float || target == WaterfallDriveTarget.LightFloat)
            {
                property = modifier.GetValue("floatName") ?? "";
                curveNames = FloatCurves;
            }
            else if (target == WaterfallDriveTarget.Color || target == WaterfallDriveTarget.LightColor)
            {
                property = modifier.GetValue("colorName") ?? "";
                curveNames = RgbaCurves;
            }
            if (target == WaterfallDriveTarget.Float && property.Length == 0) return true;

            string transformName = modifier.GetValue("transformName") ?? "";
            bool test = target == WaterfallDriveTarget.Float
                ? WaterfallLightFxPlan.IsTestIntensityFloat(property)
                : target == WaterfallDriveTarget.LightFloat && property == "Intensity";
            List<WaterfallPlumeDrivePlan> into = test ? effect.intensityDrives : effect.otherDrives;
            WaterfallPlumeDrivePlan drive = null;
            for (int i = 0; i < into.Count && drive == null; i++)
                if (into[i].target == target && into[i].transformName == transformName
                    && into[i].propertyName == property)
                    drive = into[i];
            if (drive == null)
            {
                int group = groups.IndexOf(transformName);
                if (group < 0) { group = groups.Count; groups.Add(transformName); }
                drive = new WaterfallPlumeDrivePlan
                {
                    target = target, transformName = transformName, propertyName = property,
                    testIntensity = test, group = group,
                };
                into.Add(drive);
            }
            var step = new WaterfallPlumeStep
            {
                controller = controller,
                mode = WaterfallLightFxPlan.ParseCombineMode(modifier.GetValue("combinationType")),
                curves = new List<WaterfallCurveKey>[curveNames.Length],
                randomScale = WaterfallLightFxPlan.ParseFloat(modifier.GetValue("randomnessScale"), 1f),
            };
            for (int i = 0; i < curveNames.Length; i++)
                step.curves[i] = WaterfallLightFxPlan.ParseCurve(modifier.GetNode(curveNames[i]));
            if (WaterfallLightFxPlan.ParseBool(modifier.GetValue("useRandomness"), false))
                step.random = IndexOf(controllers, modifier.GetValue("randomnessController") ?? "RandomnessController");
            drive.steps.Add(step);
            drive.mask |= 1UL << controller;
            if (step.random >= 0)
            {
                drive.mask |= 1UL << step.random;
                drive.hasRandom = true;
            }
            if (SourceInput(controllers, controller) == WaterfallPlumeInput.Random) drive.hasRandom = true;
            return true;
        }

        /// <summary>Waterfall <c>WaterfallLight.Load</c>.</summary>
        internal static WaterfallModelLightPlan ParseModelLight(ConfigNode node)
        {
            var light = new WaterfallModelLightPlan
            {
                transformName = node.GetValue("transform") ?? "",
                baseTransformName = node.GetValue("baseTransform") ?? "",
                intensity = WaterfallLightFxPlan.ParseFloat(node.GetValue("intensity"), 1f),
                range = WaterfallLightFxPlan.ParseFloat(node.GetValue("range"), 1f),
                angle = WaterfallLightFxPlan.ParseFloat(node.GetValue("angle"), 0f),
                color = WaterfallLightFxPlan.ParseColor(node.GetValue("color"), Color.white),
            };
            string type = node.GetValue("lightType");
            if (!string.IsNullOrEmpty(type) && Enum.TryParse(type.Trim(), true, out LightType parsed))
                light.type = parsed;
            return light;
        }

        /// <summary>One line of a module plan for the log.</summary>
        internal static string Describe(WaterfallPlumeModulePlan plan)
        {
            int drives = 0;
            for (int i = 0; i < plan.effects.Count; i++)
                drives += plan.effects[i].intensityDrives.Count + plan.effects[i].otherDrives.Count;
            return "'" + plan.moduleId + "' controllers=" + plan.controllers.Count.ToString(CultureInfo.InvariantCulture)
                + " effects=" + plan.effects.Count.ToString(CultureInfo.InvariantCulture)
                + " drives=" + drives.ToString(CultureInfo.InvariantCulture)
                + " engine=" + plan.hasEngineInput + " rcs=" + plan.hasRcsInput + " air=" + plan.usesAir
                + (plan.isLamp ? " lamp" : "")
                + (plan.skipped.Count > 0 ? " skipped=[" + string.Join("; ", plan.skipped.ToArray()) + "]" : "");
        }
    }
}
