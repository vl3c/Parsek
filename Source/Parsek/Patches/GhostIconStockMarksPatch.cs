using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Map icons step 6: while a targeted ghost is not on its conic (its placement this frame or
    /// the last is not Conic), stock's targeter would draw the closest-approach and intersect marks
    /// and the relative AN / DN from the ghost's orbit, which is then only a seed of its pose, not
    /// the path it flies. The Prefix hides the target from <c>OrbitTargeter.UpdateNodesAndVectors</c>
    /// for that one call (stock then skips the target block and cleans up the nodes it did not
    /// update) and the Finalizer puts it back, exceptions included. The navball target marker and
    /// the target distance read the vessel target, not this field, and stay.
    /// </summary>
    [HarmonyPatch(typeof(OrbitTargeter), "UpdateNodesAndVectors")]
    internal static class GhostTargetApproachMarksPatch
    {
        /// <summary>
        /// PURE: drop the approach marks for this target? Only for a ghost map vessel whose latest
        /// placement is fresh and not Conic. A ghost the pass has not placed keeps stock's marks.
        /// </summary>
        internal static bool ShouldDropApproachMarks(
            bool isGhostMapVessel, bool hasFreshPlacement, GhostIconMode mode)
        {
            return isGhostMapVessel && hasFreshPlacement && mode != GhostIconMode.Conic;
        }

        static void Prefix(ref OrbitDriver ___target, out OrbitDriver __state)
        {
            __state = null;
            if (___target == null || ___target.vessel == null)
                return;
            uint pid = ___target.vessel.persistentId;
            bool isGhost = GhostMapPresence.IsGhostMapVessel(pid);
            if (!isGhost)
                return;
            bool fresh = TryReadFreshPlacement(pid, out GhostIconMode mode);
            if (!ShouldDropApproachMarks(isGhost, fresh, mode))
                return;
            __state = ___target;
            ___target = null;
            ParsekLog.VerboseRateLimitedComposed("GhostIconPlace", DropKey,
                new DropLog { Pid = pid, Mode = mode }, DropFormatter, 5.0);
        }

        // One key for every pid (the targeter has one target), composed once: a steady targeted
        // ghost off its conic allocates nothing on the frames the rate limit swallows.
        private static readonly string DropKey = ParsekLog.ComposeKey("GhostIconPlace", "approach-marks");

        private struct DropLog
        {
            public uint Pid;
            public GhostIconMode Mode;
        }

        // Captures nothing: a rate-limited frame builds no string.
        private static readonly Func<DropLog, string> DropFormatter = d => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Target approach marks dropped: pid={0} mode={1} (the ghost is not on its conic)",
            d.Pid, d.Mode);

        static Exception Finalizer(Exception __exception, ref OrbitDriver ___target, OrbitDriver __state)
        {
            if (__state != null)
                ___target = __state;
            return __exception;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadFreshPlacement(uint pid, out GhostIconMode mode)
        {
            return TryReadFreshPlacement(pid, out mode, out _);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadFreshPlacement(
            uint pid, out GhostIconMode mode, out GhostStockLineRule lineRule)
        {
            mode = GhostIconMode.Conic;
            lineRule = GhostStockLineRule.NotAsked;
            if (!GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement placement)
                || !GhostIconPlacement.IsFreshForDrive(placement.Frame, Time.frameCount))
                return false;
            mode = placement.Mode;
            lineRule = placement.LineRule;
            return true;
        }
    }

    /// <summary>
    /// Map icons step 6: a Placed ghost's icon fades with the camera's distance by the planet-radius
    /// rule stock applies to a landed vessel, not by its seed orbit's semi-major axis (a pose on an
    /// ascent seeds an orbit whose axis says nothing about where the ghost is). The Prefix keeps the
    /// opacity stock starts from; the Postfix, for a Placed ghost that is not focused and whose orbit
    /// stock judged renderable, recomputes the ratio from the body radius and re-runs stock's own
    /// opacity step from the kept value (<see cref="ComputePlacedOpacity"/>). Every other renderer
    /// keeps stock's result.
    ///
    /// A ghost that is Placed only because its line had faded out (<see
    /// cref="GhostStockLineRule.HeldFadedOut"/>) fades by its own conic, the one kept aside
    /// (<see cref="ResolveFadeLength"/>): it goes back on that conic when the opacity is above 0
    /// again, so any other length can hold it off for as long as the camera stands where the two
    /// lengths disagree (todo MAP-LINE-STAYS-FADED-OUT-ON-A-LOW-ORBIT).
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "SplineOpacityUpdate")]
    internal static class GhostIconPlacedFadePatch
    {
        /// <summary>
        /// PURE: stock's <c>SplineOpacityUpdate</c> opacity step, verbatim (decompiled KSP 1.12.5):
        /// strictly inside (lower, upper) with the opacity under 1, it rises by 0.25 per second,
        /// capped at 1; otherwise a positive opacity falls by 0.25 per second, floored at 0.
        /// </summary>
        internal static float ComputePlacedOpacity(
            float opacity, float ratio, float lower, float upper, float deltaTime)
        {
            if (ratio > lower && ratio < upper && opacity < 1f)
                return Math.Min(1f, opacity + 0.25f * deltaTime);
            if (opacity > 0f)
                return Math.Max(0f, opacity - 0.25f * deltaTime);
            return opacity;
        }

        /// <summary>
        /// PURE: stock's <c>getCamVsSmaRatio</c> for a length: the map camera distance over the
        /// length in scaled space, 0 for a NaN.
        /// </summary>
        internal static float ComputeCamVsRadiusRatio(
            double cameraDistance, double radius, double inverseScaleFactor)
        {
            double ratio = cameraDistance / (Math.Abs(radius) * inverseScaleFactor);
            return double.IsNaN(ratio) ? 0f : (float)ratio;
        }

        /// <summary>
        /// PURE: the length a Placed ghost's fade is measured by: the semi-major axis of the conic
        /// kept aside when the faded line alone holds the ghost off it, so that the line comes and
        /// goes where stock's own rule has it; else the body's radius.
        /// </summary>
        internal static double ResolveFadeLength(
            GhostStockLineRule lineRule, bool hasHeldConic, double heldSemiMajorAxis, double bodyRadius)
        {
            return lineRule == GhostStockLineRule.HeldFadedOut && hasHeldConic
                    && !double.IsNaN(heldSemiMajorAxis) && !double.IsInfinity(heldSemiMajorAxis)
                    && heldSemiMajorAxis != 0.0
                ? heldSemiMajorAxis
                : bodyRadius;
        }

        /// <summary>
        /// PURE: does the Postfix re-run the fade for this renderer? A Placed ghost, not focused,
        /// whose orbit stock judged renderable (stock wrote a non-zero ratio).
        /// </summary>
        internal static bool ShouldRefade(bool isPlacedGhost, bool isFocused, float stockRatio)
        {
            return isPlacedGhost && !isFocused && stockRatio != 0f;
        }

        static void Prefix(float ___lineOpacity, out float __state)
        {
            __state = ___lineOpacity;
        }

        // Runs inside stock's per-renderer opacity update, every frame: timed as the FrameProbe's
        // vessel patches section (one bool read while no probe window is open).
        static void Postfix(OrbitRendererBase __instance, float __state,
            ref float ___lineOpacity, ref float ___CamVsSmaRatio)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                if (__instance.vessel == null)
                    return;
                uint pid = __instance.vessel.persistentId;
                if (!GhostMapPresence.IsGhostMapVessel(pid))
                    return;
                bool placed = GhostTargetApproachMarksPatch.TryReadFreshPlacement(
                        pid, out GhostIconMode mode, out GhostStockLineRule lineRule)
                    && mode == GhostIconMode.Placed;
                if (!ShouldRefade(placed, __instance.isFocused, ___CamVsSmaRatio))
                    return;
                CelestialBody body = __instance.driver != null ? __instance.driver.referenceBody : null;
                if (body == null || MapView.MapCamera == null)
                    return;
                bool held = GhostIconPlacedWriter.TryGetHeldSemiMajorAxis(pid, out double heldSma);
                float ratio = ComputeCamVsRadiusRatio(
                    MapView.MapCamera.Distance, ResolveFadeLength(lineRule, held, heldSma, body.Radius),
                    ScaledSpace.InverseScaleFactor);
                ___CamVsSmaRatio = ratio;
                ___lineOpacity = ComputePlacedOpacity(__state, ratio,
                    __instance.lowerCamVsSmaRatio, __instance.upperCamVsSmaRatio, Time.deltaTime);
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.VesselPatches, frameCostT0);
            }
        }
    }
}
