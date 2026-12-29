using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The tilting half of Sterling Systems' two-way solar panel or radiator (its DualAxisSolar
    /// modules, public source): once the part is out and has turned to the target, the module tilts
    /// a second pivot to the target's height above the part's own base.
    /// </summary>
    internal sealed class SunPitchGhostInfo
    {
        public Transform pivot;
        /// <summary>The pivot's pose at ghost build.</summary>
        public Quaternion builtRotation;
        public Vector3 axisLocal = Vector3.right;
        public float sign = -1f;
        public float minDegrees = 5f;
        public float maxDegrees = 85f;
        public float multiplier = 1f;
        public float offsetDegrees;
        public float degreesPerSecond = 15f;
        public bool minBelowHorizon;
        /// <summary>How far off the target the part may still point when the tilt begins; negative when the
        /// tilt does not wait for the turn.</summary>
        public float startsWithinDegrees = 8f;

        public float angleDegrees;
        /// <summary>The tilt has begun; until the part folds it no longer waits for the turn.</summary>
        public bool tilting;
        /// <summary>Whether <see cref="deployedRotation"/> is taken: the pose the deploy clip leaves.</summary>
        public bool holdsDeployedPose;
        public Quaternion deployedRotation;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Pure: the tilt the module aims for, from how high the target stands over the turning
        /// pivot's own plane (<paramref name="up"/> = direction to the target along the pivot's up,
        /// <paramref name="flat"/> = across it).
        /// </summary>
        internal static float SunPitchTargetDegrees(SunPitchGhostInfo p, float up, float flat)
        {
            float elevation = (float)(Math.Atan2(up, flat) * (180.0 / Math.PI));
            if (p.minBelowHorizon && elevation < 0f) return p.minDegrees;
            return Math.Min(Math.Max(elevation * p.multiplier + p.offsetDegrees, p.minDegrees), p.maxDegrees);
        }

        /// <summary>Pure: whether the tilt runs now, given how far off the target the part points.</summary>
        internal static bool SunPitchRuns(SunPitchGhostInfo p, float turnErrorDegrees)
            => p.tilting || p.startsWithinDegrees < 0f
                || Math.Abs(WithAlignmentOffset(turnErrorDegrees, 0f)) <= p.startsWithinDegrees;

        private static void DriveSunPitch(
            SunTrackingGhostInfo s, Vector3 toTarget, float turnErrorDegrees, double deltaSeconds)
        {
            SunPitchGhostInfo p = s.pitch;
            if (p?.pivot == null) return;
            if (!p.holdsDeployedPose)
            {
                p.deployedRotation = p.pivot.localRotation;
                p.holdsDeployedPose = true;
                p.angleDegrees = 0f;
            }
            if (!SunPitchRuns(p, turnErrorDegrees)) return;
            p.tilting = true;
            Vector3 local = s.pivotTransform.InverseTransformDirection(toTarget.normalized);
            float flat = (float)Math.Sqrt(local.x * local.x + local.z * local.z);
            p.angleDegrees = SlewTowardDegrees(
                p.angleDegrees, SunPitchTargetDegrees(p, local.y, flat), p.degreesPerSecond, deltaSeconds);
            p.pivot.localRotation = p.deployedRotation * Quaternion.AngleAxis(p.angleDegrees * p.sign, p.axisLocal);
        }

        /// <summary>The part folds: the pivot goes back to the deploy clip, which starts from its end pose.</summary>
        private static void ReleaseSunPitch(SunPitchGhostInfo p)
        {
            if (p == null || !p.holdsDeployedPose) return;
            if (p.pivot != null) p.pivot.localRotation = p.deployedRotation;
            p.holdsDeployedPose = p.tilting = false;
            p.angleDegrees = 0f;
        }

        private static void RestoreSunPitch(SunPitchGhostInfo p)
        {
            if (p == null) return;
            if (p.pivot != null) p.pivot.localRotation = p.builtRotation;
            p.holdsDeployedPose = p.tilting = false;
            p.angleDegrees = 0f;
        }
    }

    internal static partial class GhostVisualBuilder
    {
        internal const string TwoWaySolarPanelModuleName = "ModuleDualAxisSolarPanel";
        internal const string TwoWayRadiatorModuleName = "ModuleDualAxisDeployableRadiator";

        private static SunPitchGhostInfo TryBuildSunPitch(
            Part prefab, PartModule module, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            if ((module.moduleName != TwoWaySolarPanelModuleName && module.moduleName != TwoWayRadiatorModuleName)
                || !TryGetModuleStringField(module, "pitchPivotName", out string pivotName)
                || string.IsNullOrEmpty(pivotName)) return null;
            Transform pivot = ResolveGhostTransformForPrefabTransform(
                prefab.FindModelTransform(pivotName), modelRoot, modelNode, cloneMap);
            if (pivot == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"sun-pitch-{prefab.name}",
                    $"    Sun tilt '{prefab.name}': no pivot '{pivotName}' on the model", 60.0);
                return null;
            }
            float Read(string field, float fallback)
                => TryGetModuleFloatField(module, field, out float value) ? value : fallback;
            TryGetModuleStringField(module, "pitchRotationAxis", out string axis);
            bool waits = !TryGetModuleBoolField(module, "trackYawBeforePitch", out bool first) || first;
            var info = new SunPitchGhostInfo
            {
                pivot = pivot,
                builtRotation = pivot.localRotation,
                axisLocal = SunPitchAxis(axis),
                sign = Read("pitchAngleSign", -1f),
                minDegrees = Read("pitchMin", 5f),
                maxDegrees = Read("pitchMax", 85f),
                multiplier = Read("pitchAngleMultiplier", 1f),
                offsetDegrees = Read("pitchAngleOffset", 0f),
                degreesPerSecond = Math.Max(1f, Read("pitchTrackSpeed", 15f)),
                minBelowHorizon = TryGetModuleBoolFieldOrDefault(module, "pitchMinWhenBelowHorizon"),
                startsWithinDegrees = waits ? Read("yawAlignThreshold", 8f) : -1f,
            };
            ParsekLog.VerboseRateLimited("GhostVisual", $"sun-pitch-{prefab.name}",
                FormattableString.Invariant(
                    $"    Sun tilt '{prefab.name}': pivot='{pivotName}' axis='{axis}' sign={info.sign} ") +
                FormattableString.Invariant(
                    $"range={info.minDegrees}..{info.maxDegrees} x{info.multiplier} +{info.offsetDegrees} ") +
                FormattableString.Invariant($"speed={info.degreesPerSecond}"), 60.0);
            return info;
        }

        /// <summary>Pure: the module's axis names; an unknown one is X, as in the module.</summary>
        internal static Vector3 SunPitchAxis(string name)
        {
            switch (name?.Trim().ToUpperInvariant())
            {
                case "-X": return Vector3.left;
                case "Y":
                case "+Y": return Vector3.up;
                case "-Y": return Vector3.down;
                case "Z":
                case "+Z": return Vector3.forward;
                case "-Z": return Vector3.back;
                default: return Vector3.right;
            }
        }
    }
}
