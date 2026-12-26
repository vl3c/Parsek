using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The signed deflection a stock control surface (ModuleControlSurface) or airbrake
    /// (ModuleAeroSurface) deploys to, recorded in its DeployableExtended event's value so the
    /// ghost turns the surface the same way (0 = not recorded, the ghost keeps its built pose).
    ///
    /// Transcribed from decompiled KSP 1.12.5, with no control input:
    /// <list type="bullet">
    /// <item><description>Fixed surface (FixedCtrlSurfaceUpdate): <c>num</c> is
    /// <c>(deployInvert ? -1 : 1) * Sign(x)</c>, x the part's offset from the vessel's centre of
    /// mass along the control point's right axis, or, when <c>usesMirrorDeploy</c>,
    /// <c>(deployInvert ? -1 : 1) * (partDeployInvert ? -1 : 1) * (mirrorDeploy ? -1 : 1)</c>;
    /// the target is <c>deflectionDirection * Clamp(-num * deployAngle, +-1.5 range)</c>, posed
    /// <c>AngleAxis(d, right) * neutral</c>.</description></item>
    /// <item><description>Blade (displaceVelocity, RotatingCtrlSurfaceUpdate):
    /// <c>Clamp((deployInvert ? -1 : 1) * (partDeployInvert ? -1 : 1) * deployAngle * deflectionDirection, +-1.5 range)</c>,
    /// posed <c>neutral * AngleAxis(-d, right)</c>.</description></item>
    /// <item><description>Airbrake (ModuleAeroSurface.CtrlSurfaceUpdate):
    /// <c>Clamp((deployInvert ? -1 : 1) * aeroDeployAngle, +-1.5 range)</c>, posed like a fixed
    /// surface.</description></item>
    /// </list>
    /// </summary>
    internal static class SurfaceDeployDeflection
    {
        /// <summary>Unity's Mathf.Sign: 1 for zero and up.</summary>
        internal static float UnitySign(float f) => f >= 0f ? 1f : -1f;

        /// <summary>Unity's Mathf.Clamp, including its order of tests for an inverted range.</summary>
        internal static float UnityClamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>Pure: a fixed (non-blade) ModuleControlSurface's deployed deflection.</summary>
        internal static float FixedSurfaceDeflection(
            float deployAngle, float ctrlSurfaceRange, bool deployInvert, bool partDeployInvert,
            bool usesMirrorDeploy, bool mirrorDeploy, float deflectionDirection, float comSideX)
        {
            float invert = deployInvert ? -1f : 1f;
            float num = usesMirrorDeploy
                ? invert * (partDeployInvert ? -1f : 1f) * (mirrorDeploy ? -1f : 1f)
                : invert * UnitySign(comSideX);
            float action = UnityClamp(-num * deployAngle, -1.5f * ctrlSurfaceRange, 1.5f * ctrlSurfaceRange);
            return action * deflectionDirection;
        }

        /// <summary>Pure: a displaceVelocity blade's deployed deflection.</summary>
        internal static float BladeDeflection(
            float deployAngle, float ctrlSurfaceRange, bool deployInvert, bool partDeployInvert,
            float deflectionDirection)
        {
            float d = (deployInvert ? -1f : 1f) * (partDeployInvert ? -1f : 1f) * deployAngle * deflectionDirection;
            return UnityClamp(d, -1.5f * ctrlSurfaceRange, 1.5f * ctrlSurfaceRange);
        }

        /// <summary>Pure: an airbrake's deployed deflection.</summary>
        internal static float AirbrakeDeflection(float aeroDeployAngle, float ctrlSurfaceRange, bool deployInvert)
            => UnityClamp((deployInvert ? -1f : 1f) * aeroDeployAngle, -1.5f * ctrlSurfaceRange, 1.5f * ctrlSurfaceRange);

        /// <summary>
        /// Pure: a deflection is worth recording when it is finite and visibly non-zero (a 0 would
        /// read as "not recorded").
        /// </summary>
        internal static bool IsRecordable(float deflection)
            => !float.IsNaN(deflection) && !float.IsInfinity(deflection)
               && Math.Abs(deflection) > MinRecordableDeflectionDeg;

        /// <summary>Equal to the ghost's GhostPlaybackLogic.MinRecordedSurfaceDeflectionDeg.</summary>
        internal const float MinRecordableDeflectionDeg = 0.01f;

        /// <summary>
        /// Live: the module's deployed deflection, read from its fields and the vessel's centre of
        /// mass the way stock reads them. False when the module is not a control surface or a
        /// value cannot be read; the event then keeps value 0.
        /// </summary>
        internal static bool TryRead(PartModule module, Vessel v, out float deflection, out string detail)
        {
            deflection = 0f;
            detail = null;
            var cs = module as ModuleControlSurface;
            if (ReferenceEquals(cs, null)) return false;
            return TryReadCore(cs, v, out deflection, out detail);
        }

        // Kept out of TryRead so a headless caller with no module never JITs the Unity calls.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadCore(ModuleControlSurface cs, Vessel v, out float deflection, out string detail)
        {
            deflection = 0f;
            detail = null;
            try
            {
                float direction = LiveFields.ReadDeflectionDirection(cs);
                if (cs is ModuleAeroSurface aero)
                {
                    deflection = AirbrakeDeflection(aero.aeroDeployAngle, cs.ctrlSurfaceRange, cs.deployInvert);
                    detail = "airbrake";
                }
                else if (cs.displaceVelocity)
                {
                    deflection = BladeDeflection(cs.deployAngle, cs.ctrlSurfaceRange, cs.deployInvert,
                        cs.partDeployInvert, direction);
                    detail = "blade";
                }
                else
                {
                    float comSideX = 0f;
                    if (!cs.usesMirrorDeploy)
                    {
                        if (v == null || v.ReferenceTransform == null) { detail = "no vessel reference transform"; return false; }
                        Transform baseT = LiveFields.ReadBaseTransform(cs) ?? OwnTransform(cs);
                        comSideX = (Quaternion.Inverse(v.ReferenceTransform.rotation)
                            * (baseT.position - v.CurrentCoM)).x;
                    }
                    deflection = FixedSurfaceDeflection(cs.deployAngle, cs.ctrlSurfaceRange, cs.deployInvert,
                        cs.partDeployInvert, cs.usesMirrorDeploy, cs.mirrorDeploy, direction, comSideX);
                    detail = "fixed comSideX=" + comSideX.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                }
                detail += " direction=" + direction.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                    + " stockCurrentDeployAngle=" + cs.currentDeployAngle.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                return IsRecordable(deflection);
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name;
                deflection = 0f;
                return false;
            }
        }

        // Kept out of TryReadCore, which a headless caller runs for an airbrake, a blade or a mirrored surface.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Transform OwnTransform(ModuleControlSurface cs) => cs.transform;

        private static class LiveFields
        {
            private static readonly FieldInfo DeflectionDirection = typeof(ModuleControlSurface).GetField(
                "deflectionDirection", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            private static readonly FieldInfo BaseTransform = typeof(ModuleLiftingSurface).GetField(
                "baseTransform", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            internal static float ReadDeflectionDirection(ModuleControlSurface cs)
            {
                if (DeflectionDirection?.GetValue(cs) is float f && !float.IsNaN(f) && f != 0f)
                    return f < 0f ? -1f : 1f;
                return 1f;
            }

            internal static Transform ReadBaseTransform(ModuleControlSurface cs)
                => BaseTransform?.GetValue(cs) as Transform;
        }
    }
}
