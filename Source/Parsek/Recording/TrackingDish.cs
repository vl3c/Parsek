using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The two turning transforms of KerbalActuators' <c>WBITrackingController</c> (Pathfinder's ground station
    /// and observatory). In every physics tick it turns each about its own Y axis by a share of what is missing
    /// to its target, and keeps no signed angle and saves none, so the angle is read from the transform. One
    /// with limits is measured, and set, from the reference transform beside it. That can stand another way
    /// than the model's rest: the observatory's telescope then leaves its rest at once, so the value 0 is
    /// the rest and never an angle.
    ///
    /// The clip that unfolds the part has keys at the rest for these transforms. After a load stock holds that clip
    /// (<c>ModuleAnimateGeneric.OnStart</c>: enabled, speed 0), and Unity then puts the rest back before every
    /// drawn frame, whatever the module turned in between. While the clip plays, the dish is therefore at rest.
    /// </summary>
    internal static class TrackingDish
    {
        /// <summary>The recorded angle goes by this many degrees, so that a dish which creeps up to its target
        /// comes to stand for the recorder.</summary>
        internal const double Grain = 2.5;

        /// <summary>The recorded value of the reference's own direction where that is not the rest.</summary>
        internal const float NearZero = 0.01f;

        /// <summary>The ghost is at a recorded angle after this many seconds at the latest: what the module takes
        /// for most of its way (<c>trackingSpeed</c> 0.25 a second).</summary>
        internal const double FollowSeconds = 4.0;

        // How far off the turning circle, as the sine of half the angle, still counts as on it.
        private const double OffCircle = 0.02;

        /// <summary>Pure: what the angle counts from.</summary>
        internal static Quaternion Base(Quaternion rest, Quaternion? reference, bool limited)
            => limited && reference.HasValue ? reference.Value : rest;

        /// <summary>Pure: the angle about Y from <paramref name="from"/>, 0 to 360, by <see cref="Grain"/>; 0 for
        /// a transform still at a rest that is not on that circle.</summary>
        internal static float Angle(Quaternion local, Quaternion from, Quaternion rest)
        {
            Quaternion turn = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(from), local);
            if (IsOffCircle(turn)) return 0f;
            double degrees = 2.0 * Math.Atan2(turn.y, turn.w) * 180.0 / Math.PI;
            var angle = (float)(Math.Round(degrees / Grain) * Grain % 360.0);
            if (angle < 0f) angle += 360f;
            return angle == 0f && !IsRest(from, rest) ? NearZero : angle;
        }

        /// <summary>Pure: whether the angle 0 is the model's rest.</summary>
        internal static bool IsRest(Quaternion from, Quaternion rest)
        {
            Quaternion turn = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(from), rest);
            return !IsOffCircle(turn) && Math.Abs(turn.y) < OffCircle;
        }

        /// <summary>Pure: what the player sees: the rest while a clip holds the transform.</summary>
        internal static float Shown(bool held, Quaternion local, Quaternion from, Quaternion rest)
            => held ? 0f : Angle(local, from, rest);

        private static bool IsOffCircle(Quaternion turn)
            => Math.Sqrt((double)turn.x * turn.x + (double)turn.z * turn.z) > OffCircle;

        internal static bool IsLimited(string limitField, object module)
            => limitField != null && ModPartMember.TryReadFloat(module, limitField, out float limit) && limit != -1f;

        /// <summary>The angle of a live module's transform, for a read every physics frame; null when the model
        /// lacks one of the two transforms the module needs to turn it.</summary>
        internal static Func<float?> BindAngle(object module, string transformField, string restField, string limitField)
        {
            var part = module as PartModule;
            if (part == null) return null;
            try
            {
                return Bind(part, ModPartMember.ReadText(module, transformField),
                    ModPartMember.ReadText(module, restField), IsLimited(limitField, module));
            }
            catch (Exception ex)
            {
                // A part without a model must not stop the recorder.
                ParsekLog.VerboseRateLimited("Recorder", "tracking-dish-model",
                    $"Tracking dish: no transform to read ({ex.GetType().Name})", 60.0);
                return null;
            }
        }

        // The rest is the prefab's: the live dish may be on its way already.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Func<float?> Bind(PartModule module, string name, string referenceName, bool limited)
        {
            Part prefab = module.part.partInfo?.partPrefab;
            Transform live = module.part.FindModelTransform(name);
            Transform still = prefab != null ? prefab.FindModelTransform(name) : null;
            Transform reference = prefab != null ? prefab.FindModelTransform(referenceName) : null;
            if (live == null || still == null || reference == null) return null;
            Quaternion rest = still.localRotation, from = Base(rest, reference.localRotation, limited);
            List<KeyValuePair<Animation, string>> clips = UnfoldClips(module.part);
            return () => ReadAngle(live, clips, from, rest);
        }

        /// <summary>The clips of the part's animation modules. Both parts with this controller have one, which
        /// holds the dish, so no clip is asked which transforms it has: Unity does not tell at run time.</summary>
        internal static List<KeyValuePair<Animation, string>> UnfoldClips(Part part)
        {
            var clips = new List<KeyValuePair<Animation, string>>();
            foreach (PartModule m in part.Modules)
                if (m is ModuleAnimateGeneric unfold && !string.IsNullOrEmpty(unfold.animationName))
                    foreach (Animation model in part.FindModelAnimators(unfold.animationName))
                        clips.Add(new KeyValuePair<Animation, string>(model, unfold.animationName));
            return clips;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsHeld(List<KeyValuePair<Animation, string>> clips)
        {
            for (int i = 0; i < clips.Count; i++)
                if (clips[i].Key != null && clips[i].Key.IsPlaying(clips[i].Value)) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float? ReadAngle(Transform live, List<KeyValuePair<Animation, string>> clips, Quaternion from, Quaternion rest)
            => live != null ? Shown(IsHeld(clips), live.localRotation, from, rest) : (float?)null;
    }
}
