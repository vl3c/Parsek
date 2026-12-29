using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>What decides how a replayed cable lies (<see cref="CableShape.Solve"/>). Positions are metres from end A.</summary>
    internal struct CableShapeInput
    {
        /// <summary>End B, from end A.</summary>
        public Vector3 b;
        /// <summary>The way the cable leaves each end; unit vectors.</summary>
        public Vector3 dirA, dirB;
        /// <summary>Metres of rope.</summary>
        public float length;
        /// <summary>The way it falls, a unit vector; zero for a cable that floats.</summary>
        public Vector3 down;
        /// <summary>How far each of a few evenly spaced points of the straight line A to B is above the
        /// ground; null when there is none below. Only read with <see cref="down"/>.</summary>
        public float[] clearance;
        /// <summary>For a floating cable: the time that slowly swings its bow, seconds.</summary>
        public double time;
    }

    /// <summary>
    /// The curve of a replayed line or cable (design: docs/parsek-flight-recorder-design.md section
    /// 4.17): straight when it is taut, hanging in an arc under gravity and lying on the ground where it
    /// reaches it, a loose bow where it floats. A function of its ends, its length and the time, with no
    /// memory of the frame before, so a loop, a jump or a second look shows the same picture. Pure math.
    /// </summary>
    internal static class CableShape
    {
        internal const int MinNodes = 8;
        internal const int MaxNodes = 48;
        private const float NodeSpacingMeters = 0.25f;
        private const float TautShare = 1.002f;
        /// <summary>How far, at most, it goes straight out of a hull or a backpack before it bends off.</summary>
        private const float MaxLeadMeters = 0.5f;
        private const int SolveSteps = 18;
        private const double SwingSeconds = 40.0;
        private const double SwingDegrees = 14.0;

        internal static int NodeCountFor(float length)
            => Math.Max(MinNodes, Math.Min(MaxNodes, (int)Math.Ceiling(length / NodeSpacingMeters) + 1));

        /// <summary>Fills the first <paramref name="count"/> nodes, from end A (the origin) to end B.</summary>
        internal static void Solve(CableShapeInput c, Vector3[] nodes, int count)
        {
            float distance = c.b.magnitude;
            Vector3 along = distance > 1e-4f ? c.b / distance : c.dirA;
            if (c.length <= distance * TautShare || c.length < 1e-3f)
            {
                for (int i = 0; i < count; i++) nodes[i] = c.b * (i / (float)(count - 1));
                return;
            }

            bool hangs = c.down.sqrMagnitude > 0.25f;
            Vector3 bow = hangs ? c.down : FloatingBow(c, along);
            Vector3 side = Cross(along, bow);
            side = side.sqrMagnitude > 1e-4f ? side.normalized : Perpendicular(along);
            float lead = Math.Min(MaxLeadMeters, (c.length - distance) * 0.5f);

            // First let it hang (or bow) until all the rope is used up or the ground has it.
            float depth = Bisect(c, nodes, count, bow, side, lead, hangs, true, 0f);
            // What is left lies on the ground in bends.
            float bends = Length(nodes, count) < c.length * 0.995f
                ? Bisect(c, nodes, count, bow, side, lead, hangs, false, depth) : 0f;
            Place(c, nodes, count, bow, side, lead, hangs, depth, bends);
        }

        private static float Bisect(CableShapeInput c, Vector3[] nodes, int count, Vector3 bow, Vector3 side,
            float lead, bool hangs, bool depth, float atDepth)
        {
            float lo = 0f, hi = c.length;
            for (int i = 0; i < SolveSteps; i++)
            {
                float mid = (lo + hi) * 0.5f;
                Place(c, nodes, count, bow, side, lead, hangs, depth ? mid : atDepth, depth ? 0f : mid);
                if (Length(nodes, count) < c.length) lo = mid;
                else hi = mid;
            }
            float found = (lo + hi) * 0.5f;
            Place(c, nodes, count, bow, side, lead, hangs, depth ? found : atDepth, depth ? 0f : found);
            return found;
        }

        private static void Place(CableShapeInput c, Vector3[] nodes, int count, Vector3 bow, Vector3 side,
            float lead, bool hangs, float depth, float bends)
        {
            for (int i = 0; i < count; i++)
            {
                float u = i / (float)(count - 1), v = 1f - u;
                float drop = depth * 4f * u * v;
                // 12.2 brings the peak of u (1 - u)^4 to 1.
                Vector3 p = c.b * u + c.dirA * (lead * 12.2f * u * v * v * v * v)
                    + c.dirB * (lead * 12.2f * v * u * u * u * u)
                    + side * (bends * (float)(Math.Sin(u * Math.PI * 4.0) * Math.Sin(u * Math.PI)));
                if (hangs && c.clearance != null && c.clearance.Length > 1)
                {
                    // The lead at an end may point down too, so the ground is asked for the whole way down.
                    float below = Dot(p - c.b * u, bow);
                    drop = Math.Min(drop, ClearanceAt(c.clearance, u) - below);
                }
                nodes[i] = p + bow * drop;
            }
            nodes[0] = Vector3.zero;
            nodes[count - 1] = c.b;
        }

        private static float ClearanceAt(float[] clearance, float u)
        {
            float at = u * (clearance.Length - 1);
            int i = Math.Min(clearance.Length - 2, (int)at);
            float a = clearance[i], b = clearance[i + 1];
            if (float.IsInfinity(a) || float.IsInfinity(b)) return Math.Min(a, b);
            return a + (b - a) * (at - i);
        }

        /// <summary>A floating cable bows to the side its ends point to, and swings slowly round that.</summary>
        private static Vector3 FloatingBow(CableShapeInput c, Vector3 along)
        {
            Vector3 lean = c.dirA + c.dirB;
            lean -= along * Dot(lean, along);
            Vector3 bow = lean.sqrMagnitude > 0.01f ? lean.normalized : Perpendicular(along);
            double turn = SwingDegrees * Math.PI / 180.0 * Math.Sin(c.time % SwingSeconds / SwingSeconds * 2.0 * Math.PI);
            return bow * (float)Math.Cos(turn) + Cross(along, bow) * (float)Math.Sin(turn);
        }

        internal static float Length(Vector3[] nodes, int count)
        {
            float sum = 0f;
            for (int i = 1; i < count; i++) sum += (nodes[i] - nodes[i - 1]).magnitude;
            return sum;
        }

        internal static Vector3 Perpendicular(Vector3 v)
        {
            Vector3 other = Math.Abs(v.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 p = Cross(v, other);
            return p.sqrMagnitude > 1e-8f ? p.normalized : Vector3.right;
        }

        internal static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        internal static Vector3 Cross(Vector3 a, Vector3 b)
            => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }
}
