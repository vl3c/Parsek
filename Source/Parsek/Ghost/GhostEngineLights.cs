using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What Engine Lighting Relit's <c>EngineLightEffect</c> lights an engine by, with the
    /// player's settings in it (decompiled 1.6.4.1).</summary>
    internal sealed class EngineLightPlan
    {
        public float power, range, flicker, exhaustOffset, emissiveOffset, sideX, sideZ, emissiveMultiplier;
        public bool emissive;
        public Color exhaust, emissiveBase, emissiveLog, emissiveQuad;
    }

    /// <summary>What an engine's light shows in one frame; intensity 0 is out.</summary>
    internal struct EngineLightLevel
    {
        public float intensity, range, offset;
        public Color color;
    }

    /// <summary>The light one engine part of a ghost throws.</summary>
    internal sealed class EngineLightGhostInfo
    {
        public uint partPersistentId;
        public EngineLightPlan plan;
        public Light light;
        /// <summary>The part's engines and its nozzle glow, whose playback state the light follows.</summary>
        public List<EngineGhostInfo> engines;
        public NozzleGlowInfo glow;

        /// <summary>The level of this frame, and the engine power and glow it was worked out from.</summary>
        public EngineLightLevel shown;
        public float shownPower = -1f, shownGlow;
        /// <summary>The intensity the Unity light was last given; 0 while it is off.</summary>
        public float writtenLevel;
    }

    /// <summary>
    /// How many engine lights all ghosts together may have on: each is a real-time light over everything
    /// near it, and several replays can stand on one pad. The nearest ghosts get theirs. A ghost's wish of
    /// one frame decides the next, so the order in which ghosts are drawn does not matter; it does for one
    /// frame when several ignite together, where the first ones drawn get what fits.
    /// </summary>
    internal static class EngineLightBudget
    {
        internal const int MaxInScene = 24;

        private static readonly List<KeyValuePair<double, int>> wishes = new List<KeyValuePair<double, int>>();
        private static int frame = -1;
        private static double reach = double.PositiveInfinity;
        private static int granted;

        /// <summary>Whether a ghost this far from the camera may have its <paramref name="count"/> lights on.</summary>
        internal static bool Allows(double distance, int count, int currentFrame)
        {
            if (currentFrame != frame)
            {
                // A pause without a wish (nothing burning) is no measure of now.
                reach = currentFrame == frame + 1 ? ReachOf(wishes) : double.PositiveInfinity;
                wishes.Clear();
                frame = currentFrame;
                granted = 0;
            }
            wishes.Add(new KeyValuePair<double, int>(distance, count));
            if (distance > reach || granted + count > MaxInScene) return false;
            granted += count;
            return true;
        }

        /// <summary>The distance of the last ghost, from the nearest out, whose lights still fit.</summary>
        internal static double ReachOf(List<KeyValuePair<double, int>> wanted)
        {
            int total = 0;
            for (int i = 0; i < wanted.Count; i++) total += wanted[i].Value;
            if (total <= MaxInScene) return double.PositiveInfinity;
            wanted.Sort((a, b) => a.Key.CompareTo(b.Key));
            double last = 0.0;
            total = 0;
            for (int i = 0; i < wanted.Count; i++)
            {
                total += wanted[i].Value;
                if (total > MaxInScene) return last;
                last = wanted[i].Key;
            }
            return last;
        }
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>A ghost lights its strongest engines only, the rest stay dark.</summary>
        internal const int EngineLightsPerGhost = 8;

        private const float EngineLightMinRange = 8f;
        /// <summary>The mod draws nothing below this intensity.</summary>
        private const float EngineLightMinIntensity = 0.1f;
        /// <summary>A smaller change of power or glow is not worth a light write.</summary>
        private const float EngineLightStep = 0.005f;

        private static List<EngineLightGhostInfo> EngineLightsOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.engineLights;

        /// <summary>Pure: the mod's light power for an engine of this many kN.</summary>
        internal static float EngineLightPower(float lightPower, float maxThrust, float setting)
            => Mathf.Clamp(
                lightPower * (-4E-07f * maxThrust * maxThrust + 0.0068f * maxThrust + 0.1304f) * setting, 0f, 40f);

        /// <summary>
        /// Pure: the light at an engine power and a glow (decompiled <c>FixedUpdate</c>,
        /// <c>setIntensityFromExhaust</c>, <c>setIntensityFromEmissive</c>). The mod's random flicker is
        /// drawn at its mean, and its fade of an eighth of a second at cut-off is left out.
        /// </summary>
        internal static EngineLightLevel EngineLightLevelAt(EngineLightPlan plan, float power, float glow)
        {
            var level = new EngineLightLevel { color = plan.exhaust, range = EngineLightMinRange };
            bool burns = power > 0f, glows = plan.emissive && glow > 0.1f;
            if (burns)
            {
                float throttle = power + 0.5f * plan.flicker;
                level.intensity = 0.5f + plan.power * throttle * throttle;
                level.range += plan.range * throttle;
                level.offset = plan.exhaustOffset;
            }
            if (glows)
            {
                var log = (float)(1.0 + Math.Log10(glow));
                Color hot = plan.emissiveBase + glow * glow * plan.emissiveQuad + log * plan.emissiveLog;
                float strength = log * plan.emissiveMultiplier, exhaust = level.intensity;
                level.intensity = exhaust + strength;
                level.color = (plan.exhaust * (exhaust * 3f) + hot * strength) / (exhaust * 3f + strength);
                level.offset = plan.emissiveOffset
                    + (burns ? exhaust / level.intensity * (plan.exhaustOffset - plan.emissiveOffset) : 0f);
            }
            if (level.intensity < EngineLightMinIntensity) level.intensity = 0f;
            return level;
        }

        /// <summary>Gives each engine light the engines and the glow of its part.</summary>
        internal static void BindEngineLights(GhostPlaybackState state)
        {
            List<EngineLightGhostInfo> lights = EngineLightsOf(state);
            for (int i = 0; lights != null && i < lights.Count; i++)
            {
                EngineLightGhostInfo l = lights[i];
                l.engines = new List<EngineGhostInfo>();
                if (state.engineInfos != null)
                    foreach (EngineGhostInfo engine in state.engineInfos.Values)
                        if (engine != null && engine.partPersistentId == l.partPersistentId) l.engines.Add(engine);
                l.glow = l.plan.emissive ? state.nozzleGlows?.Find(g => g.partPersistentId == l.partPersistentId
                    && g.moduleName == nameof(FXModuleAnimateThrottle)) : null;
            }
        }

        /// <summary>Lights the engines of a ghost whose engine effects are drawn this frame, from the power
        /// and the glow playback has given them.</summary>
        internal static void UpdateEngineLights(GhostPlaybackState state)
        {
            List<EngineLightGhostInfo> lights = EngineLightsOf(state);
            if (lights == null) return;
            int lit = 0;
            bool changed = false;
            for (int i = 0; i < lights.Count; i++)
            {
                changed |= SetEngineLightLevel(lights[i], IsPartGone(state, lights[i].partPersistentId));
                if (lights[i].shown.intensity > 0f) lit++;
            }
            if (lit > 0 && (state.lastRenderDistance > ModLampLightMaxDistance || !EngineLightBudget.Allows(
                state.lastRenderDistance, Math.Min(lit, EngineLightsPerGhost), CurrentFrame()))) lit = 0;
            int on = 0;
            for (int i = 0; i < lights.Count; i++)
            {
                bool shines = lit > 0 && lights[i].shown.intensity > 0f
                    && (lit <= EngineLightsPerGhost || IsAmongStrongest(lights, i, EngineLightsPerGhost));
                WriteEngineLight(lights[i], shines);
                if (shines) on++;
            }
            if (changed)
                ParsekLog.VerboseRateLimited("GhostVisual", "engine-lights-" + (state.vesselName ?? "unknown"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Engine lights: {0} on of {1} lit, {2} engine(s), distance={3:0} (vessel='{4}')",
                        on, lit, lights.Count, state.lastRenderDistance, state.vesselName ?? "unknown"), 5.0);
        }

        /// <summary>A part that came off the ghost keeps its engines' last power.</summary>
        private static bool IsPartGone(GhostPlaybackState state, uint pid)
            => state.logicalPartIds != null && state.logicalPartIds.Count > 0 && !state.logicalPartIds.Contains(pid);

        /// <summary>Pure: the light's level for its engines' power and its glow; true when it changed.</summary>
        internal static bool SetEngineLightLevel(EngineLightGhostInfo l, bool gone)
        {
            float power = 0f;
            for (int i = 0; !gone && l.engines != null && i < l.engines.Count; i++)
                power = Math.Max(power, l.engines[i].currentPower);
            float glow = !gone && l.glow != null && l.glow.writtenLevel > 0f ? l.glow.writtenLevel : 0f;
            if (Math.Abs(power - l.shownPower) < EngineLightStep && Math.Abs(glow - l.shownGlow) < EngineLightStep
                && power > 0f == l.shownPower > 0f) return false;
            l.shownPower = power;
            l.shownGlow = glow;
            l.shown = EngineLightLevelAt(l.plan, power, glow);
            // The level is new, so whatever shines is written again.
            l.writtenLevel = l.writtenLevel > 0f ? float.NaN : 0f;
            return true;
        }

        /// <summary>Pure: whether fewer than <paramref name="count"/> lights are stronger, an equal one
        /// before it counting as stronger.</summary>
        internal static bool IsAmongStrongest(List<EngineLightGhostInfo> lights, int index, int count)
        {
            float own = lights[index].shown.intensity;
            int stronger = 0;
            for (int i = 0; i < lights.Count && stronger < count; i++)
                if (lights[i].shown.intensity > own || (i < index && lights[i].shown.intensity == own)) stronger++;
            return stronger < count;
        }

        /// <summary>Every engine light of the ghost off: its engine effects are not drawn.</summary>
        internal static void DarkenEngineLights(GhostPlaybackState state)
        {
            List<EngineLightGhostInfo> lights = EngineLightsOf(state);
            for (int i = 0; lights != null && i < lights.Count; i++) WriteEngineLight(lights[i], false);
        }

        private static void WriteEngineLight(EngineLightGhostInfo l, bool on)
        {
            float target = on ? l.shown.intensity : 0f;
            if (l.writtenLevel == target) return;
            l.writtenLevel = target;
            if (!ReferenceEquals(l.light, null)) ApplyEngineLight(l, on);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyEngineLight(EngineLightGhostInfo l, bool on)
        {
            if (l.light == null) return;
            if (on)
            {
                l.light.intensity = l.shown.intensity;
                l.light.range = l.shown.range;
                l.light.color = l.shown.color;
                l.light.transform.localPosition = new Vector3(l.plan.sideX, -l.shown.offset, l.plan.sideZ);
            }
            l.light.enabled = on;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int CurrentFrame() => Time.frameCount;
    }
}
