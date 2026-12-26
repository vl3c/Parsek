using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>The materials one ModuleColorAnimator colours on a ghost part, for a driver of its own.</summary>
    internal sealed class GhostAnimatedColor
    {
        public string moduleId;
        public List<NozzleGlowColor> colors = new List<NozzleGlowColor>();
        /// <summary>The level last written; NaN before the first write.</summary>
        public float writtenLevel = float.NaN;
    }

    /// <summary>One PLUMEFX or COLORANIMATORFX of a pulse engine.</summary>
    internal sealed class PulseEffectPlan
    {
        /// <summary>The Waterfall controller it sets; null for a colour effect.</summary>
        public string controllerName;
        public string waterfallModuleId = "";
        /// <summary>The ModuleColorAnimators it sets; null for a plume effect.</summary>
        public string[] animatorIds;
        /// <summary>The pulse of the sequence it plays in; -1 plays in every one.</summary>
        public int sequence = -1;
        public List<WaterfallCurveKey> curve;
        public float peak;

        internal bool Feeds(string moduleId, bool isFirst)
            => waterfallModuleId.Length > 0 ? waterfallModuleId == moduleId : isFirst;
    }

    /// <summary>
    /// Pure reading of one Far Future Technologies <c>ModulePulseEngineAnimator</c> (decompiled 1.4.2):
    /// an engine that burns in pulses, each a clip, a flash and a run of its plumes and lasers. Its
    /// PULSEFX, puffs left behind in space, is not drawn.
    /// </summary>
    internal sealed class PulseEnginePlan
    {
        internal const string ModuleName = "ModulePulseEngineAnimator";

        public string engineId = "";
        /// <summary>Seconds between two pulses, and how much one is stretched, by throttle.</summary>
        public List<WaterfallCurveKey> interval;
        public List<WaterfallCurveKey> speed;
        public float duration = 1f;
        public string animationName = "";
        public string lightTransformName = "";
        /// <summary>How far behind the nozzle the flash sits; 0 leaves it where the model has it.</summary>
        public float lightDistance;
        public List<WaterfallCurveKey> lightCurve;
        public float lightPeak;
        /// <summary>A ModuleColorAnimator that takes the flash's own curve.</summary>
        public string emissiveAnimatorId = "";
        public List<PulseEffectPlan> effects = new List<PulseEffectPlan>();
        public int lastSequence;

        internal static List<PulseEnginePlan> ParseAll(ConfigNode partConfig)
        {
            var plans = new List<PulseEnginePlan>();
            if (partConfig == null) return plans;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
                if (module.GetValue("name") == ModuleName) plans.Add(Parse(module));
            return plans;
        }

        internal static PulseEnginePlan Parse(ConfigNode module)
        {
            var plan = new PulseEnginePlan
            {
                engineId = module.GetValue("engineID") ?? "",
                interval = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("PulseInterval")),
                speed = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("PulseSpeed")),
                duration = Number(module.GetValue("PulseDuration"), 1f),
                animationName = module.GetValue("PulseAnimation") ?? "",
                lightTransformName = module.GetValue("PulseVFXTransformName") ?? "",
                lightCurve = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("lightIntensityCurve")),
                emissiveAnimatorId = module.GetValue("emissiveColorAnimatorID") ?? "",
            };
            plan.lightPeak = Peak(plan.lightCurve);
            if (IsTrue(module.GetValue("MovePulseVFX")))
                plan.lightDistance = Number(module.GetValue("PulseVFXDistance"), 10f);
            foreach (ConfigNode node in module.GetNodes("COLORANIMATORFX"))
                plan.effects.Add(ParseEffect(node, new PulseEffectPlan
                {
                    animatorIds = (node.GetValue("animatorIDs") ?? "")
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries),
                }));
            foreach (ConfigNode node in module.GetNodes("PLUMEFX"))
                plan.effects.Add(ParseEffect(node, new PulseEffectPlan
                {
                    controllerName = node.GetValue("waterfallControllerName") ?? "",
                    waterfallModuleId = node.GetValue("waterfallModuleID") ?? "",
                }));
            for (int i = 0; i < plan.effects.Count; i++)
                plan.lastSequence = Math.Max(plan.lastSequence, plan.effects[i].sequence);
            // Its puffs count in the sequence, though they are not drawn.
            foreach (ConfigNode node in module.GetNodes("PULSEFX"))
                plan.lastSequence = Math.Max(plan.lastSequence, Sequence(node));
            return plan;
        }

        private static PulseEffectPlan ParseEffect(ConfigNode node, PulseEffectPlan effect)
        {
            effect.sequence = Sequence(node);
            effect.curve = WaterfallLightFxPlan.ParseStockCurve(node.GetNode("timeIntensityCurve"));
            effect.peak = Peak(effect.curve);
            return effect;
        }

        private static int Sequence(ConfigNode node)
            => IsTrue(node.GetValue("sequential")) ? (int)Number(node.GetValue("sequenceID"), -1f) : -1;

        private static bool IsTrue(string raw) => bool.TryParse(raw ?? "", out bool value) && value;

        private static float Number(string raw, float fallback)
            => float.TryParse(raw ?? "", System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float value) ? value : fallback;

        private static float Peak(List<WaterfallCurveKey> curve)
        {
            float peak = 0f;
            for (int i = 0; i < curve.Count; i++) peak = Math.Max(peak, curve[i].value);
            return peak;
        }

        /// <summary>The controllers of one Waterfall module the pulses set, each with its engine's id;
        /// null for none. An effect that names no module means the part's first, whose id is passed
        /// as <paramref name="isFirst"/>.</summary>
        internal static Dictionary<string, string> PushedControllers(
            List<PulseEnginePlan> plans, string waterfallModuleId, bool isFirst)
        {
            Dictionary<string, string> pushed = null;
            for (int p = 0; p < plans.Count; p++)
                for (int e = 0; e < plans[p].effects.Count; e++)
                {
                    PulseEffectPlan effect = plans[p].effects[e];
                    if (string.IsNullOrEmpty(effect.controllerName)
                        || !effect.Feeds(waterfallModuleId, isFirst)) continue;
                    if (pushed == null) pushed = new Dictionary<string, string>(StringComparer.Ordinal);
                    pushed[effect.controllerName] = plans[p].engineId;
                }
            return pushed;
        }
    }

    /// <summary>One effect of a pulse engine on a ghost, with what it writes.</summary>
    internal sealed class GhostPulseEffect
    {
        public PulseEffectPlan plan;
        public List<WaterfallPlumeController> controllers = new List<WaterfallPlumeController>();
        public List<GhostAnimatedColor> colors = new List<GhostAnimatedColor>();
    }

    /// <summary>One pulse engine of a ghost part.</summary>
    internal sealed class GhostPulseEngine
    {
        public uint partPersistentId;
        public int engineModuleIndex = -1;
        public PulseEnginePlan plan;
        public List<GhostPulseEffect> effects = new List<GhostPulseEffect>();
        public ModClipGhostInfo clip;
        /// <summary>The part's struts, aimed again after each pose of the clip.</summary>
        public List<LookAtConstraintGhostInfo> lookAtConstraints;
        public Light light;
        public GhostAnimatedColor emissive;
        public EngineGhostInfo engine;
        /// <summary>The part's other pulse engines, whose clip moves the same transforms.</summary>
        public List<GhostPulseEngine> others = new List<GhostPulseEngine>();

        public bool running;
        /// <summary>Seconds into the pulse; 0 means the next frame starts one.</summary>
        public float progress;
        public int sequence;
        public float clipSeconds;
        /// <summary>How fast the clip plays; 0 while it stands.</summary>
        public float clipRate;
        /// <summary>Burning at the brightest of every curve, in all steps of the sequence at once.</summary>
        public bool steady;
    }
}
