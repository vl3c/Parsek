using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The trailer hitches of Feline Utility Rovers (<c>ModuleKerbetrotterHitch</c>): a sprung joint, free
    /// on three axes, between a part and its parent. The part and everything below it swing about the
    /// part's own origin. Recorded as three servo channels of the hitch part
    /// (<see cref="FirstChannel"/>), the parts of the bend's rotation vector in degrees.
    /// </summary>
    internal static class HitchBend
    {
        internal const string ModuleName = "ModuleKerbetrotterHitch";
        internal const string RingModuleName = "ModuleKerbetrotterRotateBetween";
        internal const string NodesField = "referenceNodeNames";
        internal const string EndsField = "visibleTransformNames";
        /// <summary>208 to 210, the x, y and z part of the bend. JointTurn gives these numbers out with its own.</summary>
        internal const int FirstChannel = 208;
        internal const int Channels = 3;

        /// <summary>The bend at each of the two ends, in the mod's own saved words: how the part is turned
        /// against the frame that rides what hangs on that end's node.</summary>
        internal static readonly string[] BendFields = { "rotation1", "rotation2" };

        internal static bool IsChannel(int moduleIndex)
            => moduleIndex >= FirstChannel && moduleIndex < FirstChannel + Channels;

        /// <summary>A trailer hitch that swings: the ship's own motion, never something the player did.</summary>
        internal static bool IsSwing(PartEvent evt)
            => IsChannel(evt.moduleIndex) && (evt.eventType == PartEventType.RoboticMotionStarted
                || evt.eventType == PartEventType.RoboticPositionSample
                || evt.eventType == PartEventType.RoboticMotionStopped);

        /// <summary>The two names of a "first, second" field of the module, as it reads them.</summary>
        internal static bool TryReadPair(string text, out string first, out string second)
        {
            string[] names = (text ?? "").Split(',');
            first = names[0].Replace(" ", "");
            second = names.Length == 2 ? names[1].Replace(" ", "") : null;
            return names.Length == 2;
        }

        /// <summary>A rotation as axis times degrees, the short way round. Between two bends a few degrees
        /// apart its three numbers blend like the rotation itself.</summary>
        internal static Vector3 ToVector(Quaternion q)
        {
            double sign = q.w < 0f ? -1.0 : 1.0;
            double x = q.x * sign, y = q.y * sign, z = q.z * sign;
            double sine = Math.Sqrt(x * x + y * y + z * z);
            if (sine < 1e-7) return Vector3.zero;
            double scale = 2.0 * Math.Atan2(sine, q.w * sign) * (180.0 / Math.PI) / sine;
            return new Vector3((float)(x * scale), (float)(y * scale), (float)(z * scale));
        }

        internal static Quaternion ToRotation(Vector3 bend)
        {
            double degrees = Math.Sqrt((double)bend.x * bend.x + (double)bend.y * bend.y + (double)bend.z * bend.z);
            if (degrees < 1e-5) return Quaternion.identity;
            double half = degrees * Math.PI / 360.0;
            double scale = Math.Sin(half) / degrees;
            return new Quaternion((float)(bend.x * scale), (float)(bend.y * scale), (float)(bend.z * scale),
                (float)Math.Cos(half));
        }

        /// <summary>How the mesh of one end stands in the hitch part: the end at the parent is turned back
        /// by the bend, so it stays with the parent. The other end stays with the part, turned back by the
        /// bend it was saved with: none, but for a ship that docked and was re-rooted through a bent hitch.</summary>
        internal static Quaternion EndRotation(Quaternion bend, Quaternion savedOther, int end, int parentEnd)
        {
            Quaternion q = end == parentEnd ? bend : savedOther;
            return new Quaternion(-q.x, -q.y, -q.z, q.w);
        }

        /// <summary>A ring of the bellows between the two ends (<c>Quaternion.Lerp</c>, as the mod).</summary>
        internal static Quaternion Between(Quaternion from, Quaternion to, float share)
        {
            float toSign = from.x * to.x + from.y * to.y + from.z * to.z + from.w * to.w < 0f ? -share : share;
            float x = from.x * (1f - share) + to.x * toSign, y = from.y * (1f - share) + to.y * toSign;
            float z = from.z * (1f - share) + to.z * toSign, w = from.w * (1f - share) + to.w * toSign;
            float length = (float)Math.Sqrt(x * x + y * y + z * z + w * w);
            return length > 1e-6f ? new Quaternion(x / length, y / length, z / length, w / length) : Quaternion.identity;
        }
    }
}
