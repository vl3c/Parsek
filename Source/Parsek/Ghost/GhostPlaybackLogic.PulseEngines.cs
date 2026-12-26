using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The pulse engines of a ghost (GhostPulseEngine): the mod's ModulePulseEngineAnimator.LateUpdate,
    // with the recorded engine power as the throttle and the plumes' clock.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>A frame longer than this share of a whole cycle no longer shows separate pulses: the
        /// engine then burns at the brightest of each curve, as steady flames do at every warp.</summary>
        internal const float PulseSteadyShare = 0.25f;

        /// <summary>Points the ghost's pulse engines at their engine infos.</summary>
        internal static void BindPulseEngines(GhostPlaybackState state)
        {
            List<GhostPulseEngine> pulses = state.waterfallPlumes.pulses;
            for (int p = 0; p < pulses.Count; p++)
                if (pulses[p].engineModuleIndex >= 0 && state.engineInfos != null)
                    state.engineInfos.TryGetValue(FlightRecorder.EncodeEngineKey(
                        pulses[p].partPersistentId, pulses[p].engineModuleIndex), out pulses[p].engine);
        }

        internal static void UpdatePulseEngine(GhostPulseEngine pulse, float deltaTime)
        {
            pulse.clipSeconds += pulse.clipRate * deltaTime;
            float throttle = pulse.engine != null ? pulse.engine.currentPower : 0f;
            if (throttle > 0f) BurnPulse(pulse, throttle, deltaTime);
            else if (pulse.running) StopPulse(pulse);
            WritePulseClip(pulse);
        }

        private static void BurnPulse(GhostPulseEngine pulse, float throttle, float deltaTime)
        {
            if (!pulse.running)
                for (int o = 0; o < pulse.others.Count; o++) pulse.others[o].clipRate = 0f;
            pulse.running = true;
            float stretch = WaterfallLightFxPlan.EvaluateCurve(pulse.plan.speed, throttle);
            if (!(stretch > 0f)) stretch = 1f;
            float length = stretch * pulse.plan.duration;
            float cycle = length + Math.Max(WaterfallLightFxPlan.EvaluateCurve(pulse.plan.interval, throttle), 0f);
            if (deltaTime > cycle * PulseSteadyShare)
            {
                pulse.progress = 0f;
                SetPulseClip(pulse, 0f);
                if (!pulse.steady) ApplyPulse(pulse, 0f, wholeSequence: true, brightest: true);
                pulse.steady = true;
                return;
            }
            if (pulse.steady) DarkenPulse(pulse);

            float at = pulse.progress / stretch;
            int sequence = pulse.sequence;
            if (pulse.progress == 0f)
            {
                SetPulseClip(pulse, 1f / stretch);
                pulse.progress = deltaTime;
            }
            else if (pulse.progress < cycle)
            {
                if (pulse.progress >= length) SetPulseClip(pulse, 0f);
                pulse.progress += deltaTime;
            }
            else
            {
                SetPulseClip(pulse, 0f);
                sequence = sequence < pulse.plan.lastSequence ? sequence + 1 : 0;
                pulse.progress = 0f;
            }
            pulse.sequence = sequence;
            ApplyPulse(pulse, at, wholeSequence: false, brightest: false);
        }

        /// <summary>The engine went out: dark at once, while the clip runs on to its end. A second mode
        /// of the part shares the same materials, so an engine that is off writes this once.</summary>
        private static void StopPulse(GhostPulseEngine pulse)
        {
            pulse.running = false;
            pulse.progress = 0f;
            DarkenPulse(pulse);
        }

        private static void DarkenPulse(GhostPulseEngine pulse)
        {
            pulse.steady = false;
            ApplyPulse(pulse, 0f, wholeSequence: true, brightest: false);
        }

        /// <summary>The next frame of a running engine starts a pulse; one that is out stays dark.</summary>
        internal static void RestartPulseEngine(GhostPulseEngine pulse)
        {
            if (pulse.running) StopPulse(pulse);
            pulse.sequence = 0;
            SetPulseClip(pulse, 0f);
            WritePulseClip(pulse, always: true);
        }

        // To the clip's start, playing at a rate.
        private static void SetPulseClip(GhostPulseEngine pulse, float rate)
        {
            pulse.clipSeconds = 0f;
            pulse.clipRate = rate;
        }

        // An engine that neither burns nor has its clip running leaves the pose to the part's other one.
        private static void WritePulseClip(GhostPulseEngine pulse, bool always = false)
        {
            if (pulse.clip == null || !(always || pulse.running || pulse.clipRate > 0f)) return;
            double position = Math.Min(pulse.clipSeconds / pulse.clip.seconds, 1.0);
            if (position == pulse.clip.writtenPosition) return;
            WriteModClip(pulse.clip, position);
            if (pulse.lookAtConstraints != null) ApplyLookAtConstraints(pulse.lookAtConstraints);
        }

        private static void ApplyPulse(GhostPulseEngine pulse, float at, bool wholeSequence, bool brightest)
        {
            for (int e = 0; e < pulse.effects.Count; e++)
            {
                GhostPulseEffect effect = pulse.effects[e];
                if (!wholeSequence && effect.plan.sequence >= 0 && effect.plan.sequence != pulse.sequence) continue;
                float value = brightest ? effect.plan.peak : WaterfallLightFxPlan.EvaluateCurve(effect.plan.curve, at);
                for (int c = 0; c < effect.controllers.Count; c++) effect.controllers[c].pushed = value;
                for (int c = 0; c < effect.colors.Count; c++) WriteAnimatedColor(effect.colors[c], value);
            }
            float flash = brightest ? pulse.plan.lightPeak : WaterfallLightFxPlan.EvaluateCurve(pulse.plan.lightCurve, at);
            if (pulse.emissive != null) WriteAnimatedColor(pulse.emissive, flash);
            if (!ReferenceEquals(pulse.light, null)) WritePulseLight(pulse.light, flash);
        }

        /// <summary>Sets a ModuleColorAnimator's materials to a level. The animators the pulses drive
        /// all move at 100 a second, so the level counts at once.</summary>
        internal static void WriteAnimatedColor(GhostAnimatedColor color, float level)
        {
            level = Math.Min(Math.Max(level, 0f), 1f);
            if (level == color.writtenLevel) return;
            color.writtenLevel = level;
            if (color.colors.Count > 0) WriteNozzleGlowColors(color.colors, null, level);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WritePulseLight(Light light, float intensity)
        {
            if (light == null || light.intensity == intensity) return;
            light.intensity = intensity;
            light.enabled = intensity > 0f;
        }
    }
}
