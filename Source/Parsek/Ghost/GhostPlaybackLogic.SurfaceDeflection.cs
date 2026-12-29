using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Control surfaces (ModuleControlSurface / ModuleAeroSurface): the deploy motion time, the
    // blade snap, and the recorded signed deflection a deploy event carries.
    //
    // Stock (KSP 1.12.5, decompiled ModuleControlSurface / ModuleAeroSurface):
    // - A fixed surface or an airbrake moves its deflection toward the target with
    //   MoveTowards(deflection, action, actuatorSpeed * dt) and poses
    //   ctrlSurface.localRotation = AngleAxis(deflection, right) * neutral.
    // - A displaceVelocity surface (prop / rotor blade) adds its deploy angle straight onto the
    //   deflection every frame with no rate limit (RotatingCtrlSurfaceUpdate) and poses
    //   neutral * AngleAxis(-deflection, right): the deploy lands in one physics frame.
    // - The speed every flight part uses is 25 deg/s whatever its cfg says: FixedUpdate resets
    //   actuatorSpeed to originalActuatorSpeed, which OnAwake captures before the cfg values are
    //   applied, so it is the field initializer. Measured on PP-14 (2026-11-27): AdvancedCanard
    //   (cfg 35), elevon2 (cfg 30), wingShuttleElevon1 (cfg 40), tailfin (cfg 25) and the airbrake
    //   (cfg 20) all deploy at 25 deg/s, and the harness read the live field as 25.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>The actuator speed stock flight parts use, degrees per second.</summary>
        internal const float StockFlightActuatorSpeedDegPerSec = 25f;

        /// <summary>A recorded deflection at or below this (degrees) carries no sign: the event predates it.</summary>
        internal const float MinRecordedSurfaceDeflectionDeg = 0.01f;

        /// <summary>
        /// Pure: how long a fixed surface takes to travel <paramref name="deflectionDeg"/> at
        /// stock's flight speed. A non-finite angle answers 0 (the caller keeps its default).
        /// </summary>
        internal static float SurfaceDeployMotionSeconds(float deflectionDeg)
        {
            if (float.IsNaN(deflectionDeg) || float.IsInfinity(deflectionDeg)) return 0f;
            return Math.Abs(deflectionDeg) / StockFlightActuatorSpeedDegPerSec;
        }

        /// <summary>The clip length a snapping blade states.</summary>
        internal const float SnappedSurfaceClipSeconds = 0.25f;

        /// <summary>
        /// Pure: the clip length a surface info starts with. A blade snaps, so its clip only sizes
        /// the parity window; a fixed surface's is its travel at stock's
        /// speed (never 0, which the clip clamp reads as unreadable).
        /// </summary>
        internal static float SurfaceDeployClipSeconds(float deflectionDeg, bool snaps)
        {
            if (snaps) return SnappedSurfaceClipSeconds;
            float s = SurfaceDeployMotionSeconds(deflectionDeg);
            return s > 0f ? s : DefaultDeployableClipSeconds;
        }

        /// <summary>
        /// Pure: stock's deployed rotation of a surface transform with neutral rotation
        /// <paramref name="neutral"/> deflected by <paramref name="deflectionDeg"/>.
        /// </summary>
        internal static Quaternion ComposeSurfaceDeployedRotation(
            Quaternion neutral, float deflectionDeg, SurfaceDeflectionComposition composition)
        {
            switch (composition)
            {
                case SurfaceDeflectionComposition.Fixed:
                    return TrajectoryMath.PureAngleAxis(deflectionDeg, Vector3.right) * neutral;
                case SurfaceDeflectionComposition.Blade:
                    return neutral * TrajectoryMath.PureAngleAxis(-deflectionDeg, Vector3.right);
                default:
                    return neutral;
            }
        }

        /// <summary>
        /// Pure: whether a deploy event's value is a recorded signed deflection this info can use.
        /// Only a DeployableExtended event on a surface info carries one; a 0 is an event recorded
        /// before the value existed, which keeps the built pose.
        /// </summary>
        internal static bool ShouldApplyRecordedSurfaceDeflection(
            DeployableGhostInfo info, bool deployed, float value)
        {
            if (info == null || !deployed) return false;
            if (info.surfaceComposition == SurfaceDeflectionComposition.None) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            return Math.Abs(value) > MinRecordedSurfaceDeflectionDeg;
        }

        private static void KeepBuiltSurfaceDeflection(DeployableGhostInfo info)
        {
            if (info.builtSurfaceDeployedRots != null) return;
            int count = info.transforms != null ? info.transforms.Count : 0;
            info.builtSurfaceDeployedRots = new Quaternion[count];
            for (int i = 0; i < count; i++)
                info.builtSurfaceDeployedRots[i] = info.transforms[i].deployedRot;
            info.builtSurfaceClipLengthSeconds = info.clipLengthSeconds;
            info.builtSurfaceClipAngleDeg = info.surfaceClipAngleDeg;
        }

        /// <summary>Puts back the deployed end and clip a recorded deflection rewrote, for a ghost
        /// another recording's events are about to drive.</summary>
        internal static void RestoreBuiltSurfaceDeflection(DeployableGhostInfo info)
        {
            if (info?.clips == null)
            {
                RestoreOneBuiltSurfaceDeflection(info);
                return;
            }
            for (int i = 0; i < info.clips.Count; i++) RestoreOneBuiltSurfaceDeflection(info.clips[i]);
        }

        private static void RestoreOneBuiltSurfaceDeflection(DeployableGhostInfo info)
        {
            if (info?.builtSurfaceDeployedRots == null) return;
            for (int i = 0; info.transforms != null && i < info.transforms.Count
                && i < info.builtSurfaceDeployedRots.Length; i++)
            {
                DeployableTransformState ts = info.transforms[i];
                ts.deployedRot = info.builtSurfaceDeployedRots[i];
                info.transforms[i] = ts;
            }
            info.clipLengthSeconds = info.builtSurfaceClipLengthSeconds;
            info.surfaceClipAngleDeg = info.builtSurfaceClipAngleDeg;
            info.builtSurfaceDeployedRots = null;
        }

        /// <summary>
        /// Re-poses a surface info's deployed end from a deploy event's recorded signed
        /// deflection, the way stock composes it, and scales a fixed surface's clip to the
        /// recorded travel (a scale, so a clip altered after the build keeps its factor).
        /// Returns false when the event carries no usable value.
        /// </summary>
        internal static bool ApplyRecordedSurfaceDeflection(DeployableGhostInfo info, bool deployed, float value)
        {
            if (!ShouldApplyRecordedSurfaceDeflection(info, deployed, value)) return false;
            KeepBuiltSurfaceDeflection(info);
            if (info.transforms != null)
            {
                for (int i = 0; i < info.transforms.Count; i++)
                {
                    DeployableTransformState ts = info.transforms[i];
                    ts.deployedRot = ComposeSurfaceDeployedRotation(ts.stowedRot, value, info.surfaceComposition);
                    info.transforms[i] = ts;
                }
            }
            float travel = Math.Abs(value);
            if (!info.snapsOnEvent && info.surfaceClipAngleDeg > MinRecordedSurfaceDeflectionDeg
                && Math.Abs(travel - info.surfaceClipAngleDeg) > 1e-3f)
            {
                info.clipLengthSeconds = info.clipLengthSeconds * travel / info.surfaceClipAngleDeg;
            }
            info.surfaceClipAngleDeg = travel;
            ParsekLog.VerboseRateLimited("GhostVisual", "surface-deflection-applied-" + info.partPersistentId,
                string.Format(CultureInfo.InvariantCulture,
                    "Surface deflection applied pid={0}: recorded={1:F2}deg composition={2} clip={3:F3}s snaps={4}",
                    info.partPersistentId, value, info.surfaceComposition, info.clipLengthSeconds, info.snapsOnEvent),
                30.0);
            return true;
        }
    }
}
