using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The balloon half of a <see cref="ModPoseGhostInfo"/> (<see cref="KerBalloonModule"/>): the transforms
    /// the module moves and the numbers its size follows. While the balloon is out it is posed every frame
    /// from the ghost's own place, as the module poses the real one: the rope and the balloon point away from
    /// the body, the balloon hangs at the rope's end, and its size follows the air pressure.
    /// </summary>
    internal sealed class KerBalloonGhost
    {
        public Transform balloon, rope, cap, ropeEnd;
        public Vector3 balloonRestPosition, balloonRestScale, ropeRestScale;
        public Quaternion balloonRestRotation, ropeRestRotation;
        public double minPressure, maxPressure, minScale, maxScale;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: sends a balloon to an event's or a snapshot's state; <paramref name="snap"/> shows it
        /// full or gone at once.</summary>
        internal static void SendKerBalloon(ModPoseGhostInfo p, double value, double ut, bool snap)
        {
            p.target = KerBalloonModule.StateOf(value);
            p.segmentStartUT = ut;
            p.segmentStartValue = p.target == KerBalloonModule.Inflated ? (snap ? 1.0 : 0.0)
                : p.target == KerBalloonModule.Gone && !snap ? KerBalloonModule.ShareOf(value) : 0.0;
        }

        /// <summary>Pure: the share of its full size the balloon has at <paramref name="ut"/>; 0 is packed or gone.</summary>
        internal static double KerBalloonFillAt(ModPoseGhostInfo p, double ut)
        {
            double elapsed = ut - p.segmentStartUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0.0) elapsed = 0.0;
            if (p.target == KerBalloonModule.Inflated)
                return System.Math.Min(1.0, p.segmentStartValue + elapsed / KerBalloonModule.InflateSeconds);
            return System.Math.Max(0.0, p.segmentStartValue - elapsed / KerBalloonModule.DeflateSeconds);
        }

        /// <summary>Poses every balloon of the ghost. A pure function of the UT and the ghost's place, so a
        /// second call in one frame writes the same; the KSC-scene ghosts reach only this one.</summary>
        internal static void UpdateKerBalloons(GhostPlaybackState state, double ut)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            for (int i = 0; poses != null && i < poses.Count; i++)
                if (poses[i].balloon != null) DriveKerBalloon(state, poses[i], KerBalloonFillAt(poses[i], ut));
        }

        /// <summary>Writes the balloon at a fill. One that is packed or gone is written once.</summary>
        private static bool DriveKerBalloon(GhostPlaybackState state, ModPoseGhostInfo p, double fill)
        {
            bool shown = p.target == KerBalloonModule.Inflated || fill > 0.0;
            double drawn = shown ? KerBalloonModule.Inflated : p.target;
            if (!shown && p.writtenValue == drawn) return false;
            bool changed = p.writtenValue != drawn;
            p.writtenValue = drawn;
            if (p.balloon.balloon == null) return false;
            if (changed) ShowKerBalloon(state, p, drawn);
            if (shown) PoseKerBalloon(state, p.balloon, fill);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowKerBalloon(GhostPlaybackState state, ModPoseGhostInfo p, double drawn)
        {
            KerBalloonGhost b = p.balloon;
            bool packed = drawn == KerBalloonModule.Packed;
            bool gone = drawn == KerBalloonModule.Gone;
            b.balloon.gameObject.SetActive(!gone);
            if (b.rope != null) b.rope.gameObject.SetActive(!gone);
            if (b.cap != null) b.cap.gameObject.SetActive(packed);
            if (packed)
            {
                b.balloon.localPosition = b.balloonRestPosition;
                b.balloon.localRotation = b.balloonRestRotation;
                b.balloon.localScale = b.balloonRestScale;
                if (b.rope != null)
                {
                    b.rope.localRotation = b.ropeRestRotation;
                    b.rope.localScale = b.ropeRestScale;
                }
            }
            ParsekLog.VerboseRateLimited("GhostVisual",
                "kerballoon-" + p.partPersistentId.ToString(CultureInfo.InvariantCulture) + (packed ? "-packed" : gone ? "-gone" : "-out"),
                $"KerBalloon {(packed ? "packed" : gone ? "gone" : "out")}: pid={p.partPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"vessel='{state?.vesselName ?? "unknown"}'", 1.0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PoseKerBalloon(GhostPlaybackState state, KerBalloonGhost b, double fill)
        {
            Transform at = b.balloon.parent != null ? b.balloon.parent : b.balloon;
            CelestialBody body = ResolveCachedGhostBody(state);
            if (body == null) body = FlightGlobals.currentMainBody;
            double pressure = body != null ? body.GetPressure(body.GetAltitude(at.position)) : double.NaN;
            double size = fill * KerBalloonModule.FullScale(
                pressure, b.minPressure, b.maxPressure, b.minScale, b.maxScale);
            bool aimed = TryReadGravityUp(state, at.position, out Vector3 up);
            Quaternion away = aimed ? Quaternion.FromToRotation(Vector3.forward, up) : Quaternion.identity;
            if (b.rope != null)
            {
                if (aimed) b.rope.rotation = away;
                b.rope.localScale = new Vector3(1f, 1f, (float)fill);
            }
            if (aimed) b.balloon.rotation = away;
            b.balloon.localScale = Vector3.one * (float)size;
            if (b.ropeEnd != null) b.balloon.position = b.ropeEnd.position;
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited("GhostVisual", "kerballoon-size",
                    string.Format(CultureInfo.InvariantCulture,
                        "KerBalloon size: fill={0:F2} pressure={1:F2}kPa size={2:F2} aimed={3} vessel='{4}'",
                        fill, pressure, size, aimed, state?.vesselName ?? "unknown"), 5.0);
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Binds a balloon part. The names and numbers are the saved module's: the editor writes them into the
        /// craft by size, planet and payload, and the part config's own are of one of them only.
        /// </summary>
        private static ModPoseGhostInfo BindKerBalloon(
            object module, ConfigNode saved, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            string Text(string field) => KerBalloonText(module, saved, field);
            missing = Text(KerBalloonModule.BalloonNameField);
            Transform balloon = ResolveModPartTransform(missing, modelRoot, modelNode, cloneMap, out Transform source);
            if (balloon == null) return null;
            var b = new KerBalloonGhost
            {
                balloon = balloon, balloonRestPosition = source.localPosition,
                balloonRestRotation = source.localRotation, balloonRestScale = source.localScale,
                cap = ResolveModPartTransform(Text(KerBalloonModule.CapNameField), modelRoot, modelNode, cloneMap, out _),
                ropeEnd = ResolveModPartTransform(Text(KerBalloonModule.PointNameField), modelRoot, modelNode, cloneMap, out _),
                minPressure = KerBalloonNumber(module, saved, KerBalloonModule.MinPressureField, 0.0),
                maxPressure = KerBalloonNumber(module, saved, KerBalloonModule.MaxPressureField, 0.0),
                minScale = KerBalloonNumber(module, saved, KerBalloonModule.MinScaleField, 1.0),
                maxScale = KerBalloonNumber(module, saved, KerBalloonModule.MaxScaleField, 1.0),
            };
            b.rope = ResolveModPartTransform(Text(KerBalloonModule.RopeNameField), modelRoot, modelNode, cloneMap, out source);
            if (b.rope == null)
                b.rope = ResolveModPartTransform(KerBalloonModule.ModelRopeName, modelRoot, modelNode, cloneMap, out source);
            if (b.rope != null)
            {
                b.ropeRestRotation = source.localRotation;
                b.ropeRestScale = source.localScale;
            }
            return new ModPoseGhostInfo { transform = balloon, balloon = b };
        }

        /// <summary>Pure: a value of the module, from the craft where it has one.</summary>
        internal static string KerBalloonText(object module, ConfigNode saved, string field)
        {
            string text = saved?.GetValue(field);
            return !string.IsNullOrEmpty(text) ? text : ModPartMember.ReadText(module, field);
        }

        internal static double KerBalloonNumber(object module, ConfigNode saved, string field, double none)
            => ModPartPoses.ParseTarget(KerBalloonText(module, saved, field)) ?? none;
    }
}
