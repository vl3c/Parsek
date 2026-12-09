using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One float drive of a built Waterfall light effect: the material it writes and how.</summary>
    internal sealed class WaterfallLightFxDrive
    {
        public Renderer renderer;
        public Material material;
        public string property;
        public bool testIntensity;
        public float initial;
        public List<WaterfallFloatStep> steps;
        public bool written;
        public float lastValue;
        public bool lastDrawn;
    }

    /// <summary>
    /// The Waterfall light effects one ghost lamp carries (todo GHOST-WATERFALL-LIGHT-FX-MISSING):
    /// built once with the ghost, written only when the lamp's level or, for an effect that also
    /// reads the air, the ghost's air density changes.
    /// </summary>
    internal sealed class WaterfallLightFxSet
    {
        public List<WaterfallLightFxDrive> drives = new List<WaterfallLightFxDrive>();
        public List<GameObject> roots = new List<GameObject>();
        public List<Material> materials = new List<Material>();
        public bool usesAir;
        // The light Waterfall's LightController reads: stock-driven or not, and the intensity
        // its model authored (what a light stock does not drive keeps).
        public bool controllerLightDriven = true;
        public float controllerLightAuthoredIntensity;
        public float appliedLight = float.NaN;
        public float appliedAir = float.NaN;
        // The air input the per-frame drive last resolved (0 until one resolves: vacuum).
        public float airInput;
    }

    // Waterfall light effects on a ghost lamp, driven by the lamp's level and the ghost's air.
    internal static partial class GhostPlaybackLogic
    {
        #region Waterfall light FX

        /// <summary>A change of the light or air input below this is not written again.</summary>
        internal const float WaterfallLightFxInputEpsilon = 0.002f;

        /// <summary>A material value change below this is not written again.</summary>
        internal const float WaterfallLightFxValueEpsilon = 0.0005f;

        /// <summary>
        /// Pure: whether a set must be re-evaluated for these inputs (never applied, or the light
        /// input moved, or an air-reading set's air input moved).
        /// </summary>
        internal static bool ShouldReapplyWaterfallLightFx(
            float appliedLight, float appliedAir, bool usesAir, float light, float air)
        {
            if (float.IsNaN(appliedLight)) return true;
            if (Math.Abs(appliedLight - light) > WaterfallLightFxInputEpsilon) return true;
            if (!usesAir) return false;
            return float.IsNaN(appliedAir) || Math.Abs(appliedAir - air) > WaterfallLightFxInputEpsilon;
        }

        /// <summary>
        /// The light input of a ghost lamp's Waterfall set at the lamp's current level
        /// (<see cref="WaterfallLightFxPlan.ResolveLightInput"/>).
        /// </summary>
        internal static float ResolveWaterfallLightInput(WaterfallLightFxSet set, float level)
            => WaterfallLightFxPlan.ResolveLightInput(set.controllerLightDriven, level,
                GhostVisualBuilder.ModuleLightSettledIntensity, set.controllerLightAuthoredIntensity);

        /// <summary>
        /// Writes a lamp's Waterfall effects for its current level. Called from the lamp's
        /// settled and fade writers; returns at once while nothing changed, so the per-frame
        /// light driver pays one comparison.
        /// </summary>
        internal static void ApplyWaterfallLightFx(LightGhostInfo info)
        {
            WaterfallLightFxSet set = info?.waterfallFx;
            if (set == null) return;
            ApplyWaterfallLightFxInputs(set, ResolveWaterfallLightInput(set, info.level), set.airInput);
        }

        /// <summary>
        /// Evaluates every drive of a set at these inputs and writes what changed: the material
        /// value and, for a test-intensity float, whether its renderer draws. Returns the number
        /// of drives written.
        /// </summary>
        internal static int ApplyWaterfallLightFxInputs(WaterfallLightFxSet set, float light, float air)
        {
            if (set == null) return 0;
            if (!ShouldReapplyWaterfallLightFx(set.appliedLight, set.appliedAir, set.usesAir, light, air))
                return 0;
            set.appliedLight = light;
            set.appliedAir = air;
            int written = 0;
            for (int i = 0; i < set.drives.Count; i++)
            {
                WaterfallLightFxDrive drive = set.drives[i];
                if (drive == null) continue;
                float value = WaterfallLightFxPlan.EvaluateFloatDrive(drive.initial, drive.steps, light, air);
                bool drawn = WaterfallLightFxPlan.ShouldDrawRenderer(drive.testIntensity, value);
                bool valueChanged = !drive.written || Math.Abs(value - drive.lastValue) > WaterfallLightFxValueEpsilon;
                bool drawnChanged = !drive.written || drawn != drive.lastDrawn;
                if (!valueChanged && !drawnChanged) continue;
                // Reference checks only: a headless test drives sets with no components, and the
                // writer holds Unity internal calls a test host cannot compile.
                if ((object)drive.renderer != null || (object)drive.material != null)
                    WriteWaterfallLightFxDrive(drive, value, drawn, drawnChanged, valueChanged && drawn);
                drive.written = true;
                drive.lastValue = value;
                drive.lastDrawn = drawn;
                written++;
            }
            return written;
        }

        // The Unity writes, kept out of the methods a headless test drives with no components.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteWaterfallLightFxDrive(
            WaterfallLightFxDrive drive, float value, bool drawn, bool writeDrawn, bool writeValue)
        {
            if (writeDrawn && drive.testIntensity && drive.renderer != null)
                drive.renderer.enabled = drawn;
            if (writeValue && drive.material != null)
                drive.material.SetFloat(drive.property, value);
        }

        /// <summary>Pure: how many lamps of these sets read the air (the per-frame drive's work list).</summary>
        internal static int CountWaterfallAirLightFx(IEnumerable<LightGhostInfo> infos)
        {
            int count = 0;
            if (infos == null) return 0;
            foreach (LightGhostInfo info in infos)
                if (info?.waterfallFx != null && info.waterfallFx.usesAir) count++;
            return count;
        }

        /// <summary>
        /// Drives the air-reading Waterfall light effects (a lamp's beam is drawn by the air it
        /// shines through: Waterfall multiplies it by <c>atmDensity ^ 0.5128</c>) from the air
        /// density at the ghost, the way <see cref="UpdateEngineSmokeTrailFades"/> drives smoke.
        /// Returns at the first check for a ghost with no such lamp; a lamp that is dark only
        /// records the air for when it lights. Called once per visible, unsuppressed frame.
        /// </summary>
        internal static void UpdateWaterfallLightFxAir(GhostPlaybackState state)
        {
            if (state == null || state.waterfallAirLightFxCount == 0 || state.lightInfos == null) return;
            if (!TryResolveSmokeTrailDensity(state, out double density)) return;
            float air = WaterfallLightFxPlan.ResolveAirInput(density);
            int written = 0;
            foreach (var kvp in state.lightInfos)
            {
                LightGhostInfo info = kvp.Value;
                WaterfallLightFxSet set = info?.waterfallFx;
                if (set == null || !set.usesAir) continue;
                set.airInput = air;
                written += ApplyWaterfallLightFxInputs(set, ResolveWaterfallLightInput(set, info.level), air);
            }
            if (written > 0)
                ParsekLog.VerboseRateLimited("GhostWaterfallLight", $"air-{state.vesselName}",
                    $"Waterfall light FX air: ghost \"{state.vesselName}\" body={state.lastInterpolatedBodyName} " +
                    $"alt={state.lastInterpolatedAltitude.ToString("F0", CultureInfo.InvariantCulture)} " +
                    $"density={density.ToString("G4", CultureInfo.InvariantCulture)} " +
                    $"airInput={air.ToString("F3", CultureInfo.InvariantCulture)} drivesWritten={written}", 5.0);
        }

        #endregion
    }
}
