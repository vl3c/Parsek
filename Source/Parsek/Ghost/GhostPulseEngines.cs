using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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

    /// <summary>Drives the pulse engines of a ghost: <c>ModulePulseEngineAnimator.LateUpdate</c>, with the
    /// recorded engine power as the throttle and the plumes' clock.</summary>
    internal static class GhostPulseEngines
    {
        /// <summary>A frame longer than this share of a whole cycle no longer shows separate pulses: the
        /// engine then burns at the brightest of each curve, as steady flames do at every warp.</summary>
        internal const float SteadyShare = 0.25f;

        internal static bool Feeds(this PulseEffectPlan effect, string waterfallModuleId, bool isFirst)
            => effect.waterfallModuleId.Length > 0 ? effect.waterfallModuleId == waterfallModuleId : isFirst;

        /// <summary>Points the ghost's pulse engines at their engine infos.</summary>
        internal static void Bind(GhostPlaybackState state)
        {
            List<GhostPulseEngine> pulses = state.waterfallPlumes.pulses;
            for (int p = 0; p < pulses.Count; p++)
                if (pulses[p].engineModuleIndex >= 0 && state.engineInfos != null)
                    state.engineInfos.TryGetValue(FlightRecorder.EncodeEngineKey(
                        pulses[p].partPersistentId, pulses[p].engineModuleIndex), out pulses[p].engine);
        }

        internal static void Update(GhostPulseEngine pulse, float deltaTime)
        {
            pulse.clipSeconds += pulse.clipRate * deltaTime;
            float throttle = pulse.engine != null ? pulse.engine.currentPower : 0f;
            if (throttle > 0f) Burn(pulse, throttle, deltaTime);
            else if (pulse.running) Stop(pulse);
            WriteClip(pulse);
        }

        private static void Burn(GhostPulseEngine pulse, float throttle, float deltaTime)
        {
            pulse.running = true;
            float stretch = WaterfallLightFxPlan.EvaluateCurve(pulse.plan.speed, throttle);
            if (!(stretch > 0f)) stretch = 1f;
            float length = stretch * pulse.plan.duration;
            float cycle = length + Math.Max(WaterfallLightFxPlan.EvaluateCurve(pulse.plan.interval, throttle), 0f);
            if (deltaTime > cycle * SteadyShare)
            {
                pulse.progress = 0f;
                SetClip(pulse, 0f);
                if (!pulse.steady) Apply(pulse, 0f, wholeSequence: true, brightest: true);
                pulse.steady = true;
                return;
            }
            if (pulse.steady) Darken(pulse);

            float at = pulse.progress / stretch;
            int sequence = pulse.sequence;
            if (pulse.progress == 0f)
            {
                SetClip(pulse, 1f / stretch);
                pulse.progress = deltaTime;
            }
            else if (pulse.progress < cycle)
            {
                if (pulse.progress >= length) SetClip(pulse, 0f);
                pulse.progress += deltaTime;
            }
            else
            {
                SetClip(pulse, 0f);
                sequence = sequence < pulse.plan.lastSequence ? sequence + 1 : 0;
                pulse.progress = 0f;
            }
            pulse.sequence = sequence;
            Apply(pulse, at, wholeSequence: false, brightest: false);
        }

        /// <summary>The engine went out: dark at once, while the clip runs on to its end. A second mode
        /// of the part shares the same materials, so an engine that is off writes this once.</summary>
        private static void Stop(GhostPulseEngine pulse)
        {
            pulse.running = false;
            pulse.progress = 0f;
            Darken(pulse);
        }

        private static void Darken(GhostPulseEngine pulse)
        {
            pulse.steady = false;
            Apply(pulse, 0f, wholeSequence: true, brightest: false);
        }

        /// <summary>The next frame of a running engine starts a pulse; one that is out stays dark.</summary>
        internal static void Restart(GhostPulseEngine pulse)
        {
            if (pulse.running) Stop(pulse);
            pulse.sequence = 0;
            SetClip(pulse, 0f);
            WriteClip(pulse);
        }

        // To the clip's start, playing at a rate.
        private static void SetClip(GhostPulseEngine pulse, float rate)
        {
            pulse.clipSeconds = 0f;
            pulse.clipRate = rate;
        }

        private static void WriteClip(GhostPulseEngine pulse)
        {
            if (pulse.clip == null) return;
            double position = Math.Min(pulse.clipSeconds / pulse.clip.seconds, 1.0);
            if (position == pulse.clip.writtenPosition) return;
            GhostPlaybackLogic.WriteModClip(pulse.clip, position);
            if (pulse.lookAtConstraints != null) GhostPlaybackLogic.ApplyLookAtConstraints(pulse.lookAtConstraints);
        }

        private static void Apply(GhostPulseEngine pulse, float at, bool wholeSequence, bool brightest)
        {
            for (int e = 0; e < pulse.effects.Count; e++)
            {
                GhostPulseEffect effect = pulse.effects[e];
                if (!wholeSequence && effect.plan.sequence >= 0 && effect.plan.sequence != pulse.sequence) continue;
                float value = brightest ? effect.plan.peak : WaterfallLightFxPlan.EvaluateCurve(effect.plan.curve, at);
                for (int c = 0; c < effect.controllers.Count; c++) effect.controllers[c].pushed = value;
                for (int c = 0; c < effect.colors.Count; c++) WriteColor(effect.colors[c], value);
            }
            float flash = brightest ? pulse.plan.lightPeak : WaterfallLightFxPlan.EvaluateCurve(pulse.plan.lightCurve, at);
            if (pulse.emissive != null) WriteColor(pulse.emissive, flash);
            if (!ReferenceEquals(pulse.light, null)) WriteLight(pulse.light, flash);
        }

        /// <summary>Sets a ModuleColorAnimator's materials to a level. The animators the pulses drive
        /// all move at 100 a second, so the level counts at once.</summary>
        internal static void WriteColor(GhostAnimatedColor color, float level)
        {
            level = Math.Min(Math.Max(level, 0f), 1f);
            if (level == color.writtenLevel) return;
            color.writtenLevel = level;
            if (color.colors.Count > 0) GhostPlaybackLogic.WriteNozzleGlowColors(color.colors, null, level);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteLight(Light light, float intensity)
        {
            if (light == null || light.intensity == intensity) return;
            light.intensity = intensity;
            light.enabled = intensity > 0f;
        }
    }
}
