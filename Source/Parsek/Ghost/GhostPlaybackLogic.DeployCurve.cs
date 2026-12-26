using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // The shape of a deployable clip between its two ends (todo GHOST-DEPLOY-MOTION-TIMING item 2).
    //
    // Stock plays a deploy clip at a constant speed, so its normalized time moves linearly from the
    // stowed end to the deployed end, but the POSE does not: clips ease in and out, hold still and
    // then move, move in stages, turn past 180 degrees, go out and back, or spin a drill bit. The
    // build samples each clip densely on a temporary prefab clone and keeps the fewest keys whose
    // piecewise blend stays within a small tolerance of every dense sample
    // (SelectDeployCurveKeys); playback blends between the two keys around the transition
    // fraction. Each key step turns at most MaxDeployCurveKeyStepDeg, so a short-path blend between
    // neighbouring keys follows the real direction and a 330 degree fold stays 330 degrees.
    // Everything here is managed math (no Unity ECall), so it runs under xUnit.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Dense build-time samples per second of clip.</summary>
        internal const float DeployCurveDenseSamplesPerSecond = 30f;
        internal const int MinDeployCurveDenseIntervals = 24;
        internal const int MaxDeployCurveDenseIntervals = 180;
        /// <summary>The most dense intervals one key segment may span (bounds the build cost).</summary>
        internal const int MaxDeployCurveKeySpan = 48;
        /// <summary>The most one key step may turn, so the short-path blend keeps the real direction.</summary>
        internal const float MaxDeployCurveKeyStepDeg = 90f;
        /// <summary>Largest allowed key-blend error, in metres measured in the part model's frame.</summary>
        internal const float DeployCurvePositionToleranceMeters = 0.0005f;
        internal const float DeployCurveRotationToleranceDeg = 0.25f;
        internal const float DeployCurveScaleTolerance = 0.002f;

        /// <summary>Pure: how many dense intervals a clip of this length is sampled at.</summary>
        internal static int ResolveDeployCurveDenseIntervals(float clipSeconds)
        {
            float seconds = ClampDeployableClipSeconds(clipSeconds);
            int intervals = (int)Math.Ceiling(seconds * DeployCurveDenseSamplesPerSecond);
            return Math.Min(Math.Max(intervals, MinDeployCurveDenseIntervals), MaxDeployCurveDenseIntervals);
        }

        /// <summary>Pure: the angle in degrees between two rotations (sign of the quaternion ignored).</summary>
        internal static float QuaternionAngleDeg(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            double na = Math.Sqrt((double)a.x * a.x + (double)a.y * a.y + (double)a.z * a.z + (double)a.w * a.w);
            double nb = Math.Sqrt((double)b.x * b.x + (double)b.y * b.y + (double)b.z * b.z + (double)b.w * b.w);
            if (na > 1e-12 && nb > 1e-12) dot /= na * nb;
            if (dot >= 1.0) return 0f;
            return (float)(2.0 * Math.Acos(dot) * (180.0 / Math.PI));
        }

        /// <summary>Pure: short-path spherical blend, normalized (managed twin of Quaternion.Slerp).</summary>
        internal static Quaternion SlerpShortPath(Quaternion a, Quaternion b, float t)
        {
            double ax = a.x, ay = a.y, az = a.z, aw = a.w;
            double bx = b.x, by = b.y, bz = b.z, bw = b.w;
            double dot = ax * bx + ay * by + az * bz + aw * bw;
            if (dot < 0.0)
            {
                dot = -dot; bx = -bx; by = -by; bz = -bz; bw = -bw;
            }
            double s0, s1;
            if (dot > 0.9995)
            {
                s0 = 1.0 - t;
                s1 = t;
            }
            else
            {
                double theta0 = Math.Acos(Math.Min(dot, 1.0));
                double sin0 = Math.Sin(theta0);
                double theta = theta0 * t;
                s1 = Math.Sin(theta) / sin0;
                s0 = Math.Cos(theta) - dot * s1;
            }
            double x = s0 * ax + s1 * bx, y = s0 * ay + s1 * by, z = s0 * az + s1 * bz, w = s0 * aw + s1 * bw;
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (n < 1e-12) return a;
            return new Quaternion((float)(x / n), (float)(y / n), (float)(z / n), (float)(w / n));
        }

        internal static Vector3 LerpVector(Vector3 a, Vector3 b, float t)
            => new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);

        private static float DistanceSqr(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>
        /// Pure: the dense samples kept as keys, as indices into 0..N (first 0, last N). A key span
        /// grows while blending its two ends reproduces every dense sample inside it within the
        /// tolerances for every track, no end-to-end turn exceeds
        /// <see cref="MaxDeployCurveKeyStepDeg"/> and it covers at most <paramref name="maxSpan"/>
        /// intervals. Dense samples are evenly spaced, so a sample's blend weight is its index
        /// share of the span. <paramref name="positionTolerance"/> is per track (local units).
        /// </summary>
        internal static int[] SelectDeployCurveKeys(
            Vector3[][] positions, Quaternion[][] rotations, Vector3[][] scales,
            float[] positionTolerance, float rotationToleranceDeg, float scaleTolerance, int maxSpan)
        {
            int tracks = positions != null ? positions.Length : 0;
            int last = tracks > 0 && positions[0] != null ? positions[0].Length - 1 : 0;
            var keys = new List<int> { 0 };
            if (last <= 0) return keys.ToArray();
            if (maxSpan < 1) maxSpan = 1;

            int a = 0;
            while (a < last)
            {
                int best = a + 1;
                int limit = Math.Min(last, a + maxSpan);
                for (int b = a + 2; b <= limit; b++)
                {
                    if (!DeployCurveSpanFits(positions, rotations, scales, positionTolerance,
                            rotationToleranceDeg, scaleTolerance, a, b))
                        break;
                    best = b;
                }
                keys.Add(best);
                a = best;
            }
            return keys.ToArray();
        }

        private static bool DeployCurveSpanFits(
            Vector3[][] positions, Quaternion[][] rotations, Vector3[][] scales,
            float[] positionTolerance, float rotationToleranceDeg, float scaleTolerance, int a, int b)
        {
            float scaleTolSqr = scaleTolerance * scaleTolerance;
            for (int j = 0; j < positions.Length; j++)
            {
                Vector3[] p = positions[j];
                Quaternion[] r = rotations[j];
                Vector3[] s = scales[j];
                if (QuaternionAngleDeg(r[a], r[b]) > MaxDeployCurveKeyStepDeg) return false;
                float tol = positionTolerance != null && j < positionTolerance.Length
                    ? positionTolerance[j] : DeployCurvePositionToleranceMeters;
                float posTolSqr = tol * tol;
                for (int i = a + 1; i < b; i++)
                {
                    float u = (float)(i - a) / (b - a);
                    if (DistanceSqr(LerpVector(p[a], p[b], u), p[i]) > posTolSqr) return false;
                    if (DistanceSqr(LerpVector(s[a], s[b], u), s[i]) > scaleTolSqr) return false;
                    if (QuaternionAngleDeg(SlerpShortPath(r[a], r[b], u), r[i]) > rotationToleranceDeg) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Pure: the key segment holding <paramref name="fraction"/> and the blend weight inside
        /// it. Fractions outside the keys clamp to the first / last segment end.
        /// </summary>
        internal static int FindDeployCurveSegment(float[] fractions, float fraction, out float u)
        {
            int last = fractions.Length - 1;
            if (last < 1 || fraction <= fractions[0])
            {
                u = 0f;
                return 0;
            }
            if (fraction >= fractions[last])
            {
                u = 1f;
                return last - 1;
            }
            int lo = 0, hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (fractions[mid] <= fraction) lo = mid; else hi = mid;
            }
            float span = fractions[lo + 1] - fractions[lo];
            u = span > 1e-9f ? (fraction - fractions[lo]) / span : 0f;
            return lo;
        }

        /// <summary>Pure: where an animation of <paramref name="seconds"/> runs in a motion that lasts
        /// as long as the part's longest one: from its start, out and back, then it waits.</summary>
        internal static DeployClipSpan SpanInMotion(float seconds, float motionSeconds)
            => seconds > 0f && seconds < motionSeconds
                ? new DeployClipSpan { share = seconds / motionSeconds, backAtOnce = true } : default;

        /// <summary>
        /// Pure: the spans of two clips one deploy plays together, and the motion's length. Both
        /// start with the deploy. On the way back a shorter SECOND clip waits and ends with the
        /// first (DMagic's bay door closes behind its instrument), while a shorter FIRST clip starts
        /// back at once.
        /// </summary>
        internal static float SpanTwoClips(
            float firstSeconds, float secondSeconds, out DeployClipSpan first, out DeployClipSpan second)
        {
            first = default;
            second = default;
            if (!(firstSeconds > 0f) || !(secondSeconds > 0f)) return Math.Max(firstSeconds, secondSeconds);
            if (firstSeconds > secondSeconds)
                second.share = secondSeconds / firstSeconds;
            else if (firstSeconds < secondSeconds)
                first = new DeployClipSpan { share = firstSeconds / secondSeconds, backAtOnce = true };
            return Math.Max(firstSeconds, secondSeconds);
        }

        /// <summary>Pure: where a clip stands, 0 to 1, when its motion stands at <paramref name="fraction"/>.</summary>
        internal static float ClipFraction(DeployClipSpan span, float fraction, bool retracting)
        {
            if (!(span.share > 0f) || span.share >= 1f) return fraction;
            float start = retracting && span.backAtOnce ? 1f - span.share : 0f;
            return Math.Min(Math.Max((fraction - start) / span.share, 0f), 1f);
        }

        /// <summary>True when a transform carries a sampled clip shape.</summary>
        internal static bool HasDeployCurve(DeployableTransformState ts)
            => ts.curveFractions != null && ts.curveFractions.Length >= 2
               && ts.curvePos != null && ts.curvePos.Length == ts.curveFractions.Length
               && ts.curveRot != null && ts.curveRot.Length == ts.curveFractions.Length
               && ts.curveScale != null && ts.curveScale.Length == ts.curveFractions.Length;

        /// <summary>Pure: a transform's pose on its clip shape in segment <paramref name="segment"/> at weight <paramref name="u"/>.</summary>
        internal static void EvaluateDeployCurveSegment(
            DeployableTransformState ts, int segment, float u,
            out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            pos = LerpVector(ts.curvePos[segment], ts.curvePos[segment + 1], u);
            rot = SlerpShortPath(ts.curveRot[segment], ts.curveRot[segment + 1], u);
            scale = LerpVector(ts.curveScale[segment], ts.curveScale[segment + 1], u);
        }

        /// <summary>
        /// Pure: a transform's in-between pose at <paramref name="fraction"/>: on its clip shape
        /// when it has one, else the straight blend of its two ends.
        /// </summary>
        internal static void EvaluateDeployablePose(
            DeployableTransformState ts, float fraction,
            out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            if (HasDeployCurve(ts))
            {
                int segment = FindDeployCurveSegment(ts.curveFractions, fraction, out float u);
                EvaluateDeployCurveSegment(ts, segment, u, out pos, out rot, out scale);
                return;
            }
            pos = LerpVector(ts.stowedPos, ts.deployedPos, fraction);
            rot = SlerpShortPath(ts.stowedRot, ts.deployedRot, fraction);
            scale = LerpVector(ts.stowedScale, ts.deployedScale, fraction);
        }
    }
}
