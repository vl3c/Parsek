using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>One enabled <c>AnimationState</c> of a playing <c>Animation</c>, read on one
    /// frame: everything Unity's legacy sampler reads from the state to pose the clip.</summary>
    internal struct PartParityClipReading
    {
        /// <summary>Which Animation of the part (its place among them) and which clip.</summary>
        internal string Key;
        internal float Speed;

        /// <summary><c>(int)WrapMode</c>; 8 is <c>ClampForever</c>.</summary>
        internal int WrapMode;
        internal float Time;
        internal float Length;
        internal float Weight;
        internal int Layer;

        /// <summary><c>(int)AnimationBlendMode</c>.</summary>
        internal int BlendMode;
    }

    /// <summary>
    /// Whether the animations a part still "plays" can move it (design 4.1). Unity's
    /// <c>Animation.isPlaying</c> is true while any state is enabled, also one held at speed 0:
    /// stock's heat, throttle, RCS and <c>ModuleAnimateGeneric</c> modules keep theirs that way for
    /// good and pose it by writing <c>normalizedTime</c>. The sampled pose (transforms and
    /// animated material properties) is a function of each enabled state's clip, time, weight,
    /// layer and blend mode, so it cannot change while those stay the same. Speed 0 alone proves
    /// nothing, because a module may still be writing the time: the readings must also have been
    /// identical, bit for bit, over a window of <see cref="HoldSeconds"/> and
    /// <see cref="HoldFrames"/> frames. A state running at another speed never holds, except a
    /// <c>ClampForever</c> one past the end it runs to, whose pose is the clip's last frame.
    /// </summary>
    internal sealed class PartParityAnimationHold
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        internal const double HoldSeconds = PartParitySweepPlan.MinSettleSeconds;

        /// <summary>The unchanged frames the window must also hold: one slow frame longer than
        /// the window would prove nothing about the frames in it.</summary>
        internal const int HoldFrames = 5;

        internal const int WrapClampForever = 8;

        private List<PartParityClipReading> anchor;
        private double since;
        private int frames;

        /// <summary>Takes one frame's readings (null or empty: an animation plays and no state is
        /// enabled, which proves nothing) and returns whether the pose is held.</summary>
        internal bool Observe(double now, List<PartParityClipReading> readings)
        {
            if (!CannotAdvance(readings))
            {
                anchor = null;
                return false;
            }
            if (anchor == null || !SamePose(anchor, readings))
            {
                anchor = readings;
                since = now;
                frames = 1;
                return false;
            }
            frames++;
            return frames > HoldFrames && now - since >= HoldSeconds;
        }

        /// <summary>No state's clock can move its pose: each has speed 0, or is a
        /// <c>ClampForever</c> one past the end it runs to. False with no state.</summary>
        internal static bool CannotAdvance(IList<PartParityClipReading> readings)
        {
            if (readings == null || readings.Count == 0) return false;
            foreach (PartParityClipReading r in readings)
                if (r.Speed != 0f && !PastItsEnd(r)) return false;
            return true;
        }

        private static bool PastItsEnd(PartParityClipReading r)
            => r.WrapMode == WrapClampForever && ((r.Speed > 0f && r.Time >= r.Length) || (r.Speed < 0f && r.Time <= 0f));

        /// <summary>The same states with the same pose inputs, exactly.</summary>
        internal static bool SamePose(IList<PartParityClipReading> a, IList<PartParityClipReading> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                PartParityClipReading x = a[i], y = b[i];
                if (!string.Equals(x.Key, y.Key, StringComparison.Ordinal) || PoseTime(x) != PoseTime(y)
                    || x.Weight != y.Weight || x.Layer != y.Layer || x.BlendMode != y.BlendMode || x.WrapMode != y.WrapMode)
                    return false;
            }
            return true;
        }

        private static float PoseTime(PartParityClipReading r)
            => PastItsEnd(r) ? (r.Speed > 0f ? r.Length : 0f) : r.Time;

        /// <summary>Every reading for the log: <c>key speed= wrap= t= w=</c>, t normalized.</summary>
        internal static string Describe(IList<PartParityClipReading> readings)
        {
            if (readings == null || readings.Count == 0) return "no enabled state";
            var sb = new StringBuilder();
            foreach (PartParityClipReading r in readings)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(r.Key).Append(" speed=").Append(r.Speed.ToString("0.###", Ic))
                    .Append(" wrap=").Append(r.WrapMode.ToString(Ic))
                    .Append(" t=").Append((r.Length > 0f ? r.Time / r.Length : r.Time).ToString("0.####", Ic))
                    .Append(" w=").Append(r.Weight.ToString("0.###", Ic));
            }
            return sb.ToString();
        }
    }
}
