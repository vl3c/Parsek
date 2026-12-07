using System;

namespace Parsek.Display
{
    /// <summary>
    /// What the polyline decide pass published for one recording on one frame (map icons plan,
    /// step 5). <see cref="OnLeg"/> carries a point; the other states say why none exists, so a
    /// reader can tell "the line here is a conic" from "nothing was decided this frame".
    /// </summary>
    internal enum PolylineHeadState : byte
    {
        /// <summary>Nothing published for the recording on that frame.</summary>
        None = 0,

        /// <summary>The head sits on the drawn bracket pair of the head leg.</summary>
        OnLeg = 1,

        /// <summary>The recording has no traced legs (an orbit-only recording the forward pass
        /// draws as conics): no polyline head exists, the stock orbit places the icon.</summary>
        NoLeg = 2,

        /// <summary>The head leg draws but carries no per-sample UTs of its own length, so no
        /// bracket can be read on it.</summary>
        NoSampleUTs = 3,
    }

    /// <summary>The answer a reader gets for a recording on a frame.</summary>
    internal enum PolylineHeadRead : byte
    {
        /// <summary>A head point published this frame.</summary>
        Point = 0,

        /// <summary>Nothing published for the recording (not walked, hidden, no leg covers the
        /// head, a deorbit-tail sweep, the boundary-overlap secondary, not in map view).</summary>
        NotPublished = 1,

        /// <summary>An entry from another frame: never read.</summary>
        StaleFrame = 2,

        /// <summary>Published this frame as a leg-less recording.</summary>
        NoLeg = 3,

        /// <summary>Published this frame, but the head leg has no per-sample UTs.</summary>
        NoSampleUTs = 4,
    }

    /// <summary>
    /// One published head: the ghost's current point on its drawn polyline, body-relative in
    /// doubles (<c>head - body.position</c>, world axes, metres), stamped with the frame and the
    /// head UT it was decided for. Valid only on <see cref="Frame"/>: the world axes, the body's
    /// spin and the floating origin all move between frames.
    /// </summary>
    internal struct PolylineHeadPoint
    {
        public PolylineHeadState State;
        public int Frame;
        public double HeadUT;
        public int LegIndex;
        /// <summary>The drawn pair is <c>[BracketIndex, BracketIndex + 1]</c>.</summary>
        public int BracketIndex;
        public double BracketFraction;
        public int DrawStart;
        public int DrawEnd;
        /// <summary>True when the point was rotated onto the bracketing conic seam the way the
        /// draw's conic anchor rotates the leg.</summary>
        public bool Anchored;
        public string BodyName;
        public CelestialBody Body;
        public Vector3d BodyRelative;
    }

    /// <summary>A rotation in doubles (x, y, z, w), the layout of Unity's <c>Quaternion</c>.</summary>
    internal struct HeadRotation
    {
        public double X;
        public double Y;
        public double Z;
        public double W;

        internal static readonly HeadRotation Identity = new HeadRotation { W = 1.0 };
    }

    /// <summary>
    /// PURE head math for the polyline decide pass (map icons plan step 5): where on the drawn
    /// line the ghost is, computed before stock reads the icon (the draw itself runs later, in
    /// <c>Camera.onPreCull</c>). Each function mirrors one transform the leg draw applies
    /// (<c>GhostTrajectoryPolylineRenderer.TryDrawLeg</c> and its conic anchor), in doubles and
    /// body-relative instead of floats in scaled space. No Unity call: xUnit-testable.
    /// </summary>
    internal static class PolylineHeadMath
    {
        /// <summary>Below this squared scaled length the conic anchor refuses a vector
        /// (the draw's <c>1e-10f</c> guard).</summary>
        internal const double AnchorMinScaledSqrMagnitude = 1e-10;

        /// <summary>Unity's <c>Quaternion.Slerp</c> interpolates the arc below this |dot| and
        /// takes the normalized linear blend at or above it.</summary>
        internal const double UnitySlerpLinearDot = 0.95;

        /// <summary>Absolute floor for the conic-anchor seam-residual reject (km); covers small-radius bodies.</summary>
        internal const float AnchorMaxResidualKm = 50f;

        /// <summary>Relative (fraction of leg radius) ceiling for the conic-anchor seam-residual reject.</summary>
        internal const float AnchorMaxRelResidual = 0.05f;

        /// <summary>
        /// The conic anchor's seam-residual reject (the body of
        /// <c>GhostTrajectoryPolylineRenderer.IsSeamResidualTooLarge</c>, which forwards here so
        /// the draw and the published head read one rule): true when either radial residual
        /// exceeds <see cref="AnchorMaxResidualKm"/> or the larger one exceeds
        /// <see cref="AnchorMaxRelResidual"/> of the leg radius. Pure.
        /// </summary>
        internal static bool SeamResidualTooLarge(
            float predResidStartKm, float predResidEndKm, float legRadiusKm)
        {
            if (predResidStartKm > AnchorMaxResidualKm || predResidEndKm > AnchorMaxResidualKm)
                return true;
            float relResid = legRadiusKm > 1f
                ? Math.Max(predResidStartKm, predResidEndKm) / legRadiusKm : 0f;
            return relResid > AnchorMaxRelResidual;
        }

        /// <summary>
        /// The marker ride's bracket (the body of
        /// <c>GhostTrajectoryPolylineRenderer.ResolveMarkerBracket</c>, which forwards here): the
        /// pair <c>[idx, idx+1]</c> with the first <c>i</c> where <c>head &lt;= recordedUTs[i+1]</c>,
        /// else the last pair, and the clamped float fraction along it. Requires
        /// <c>m &gt;= 2</c> and <c>recordedUTs.Length == m</c> (the caller's guard). Pure.
        /// </summary>
        internal static void MarkerRideBracket(double[] recordedUTs, int m, double headUT,
            out int idx, out float frac)
        {
            idx = m - 2;
            for (int i = 0; i < m - 1; i++)
            {
                if (headUT <= recordedUTs[i + 1]) { idx = i; break; }
            }
            double u0 = recordedUTs[idx], u1 = recordedUTs[idx + 1];
            frac = u1 > u0 ? (float)((headUT - u0) / (u1 - u0)) : 0f;
            if (frac < 0f) frac = 0f; else if (frac > 1f) frac = 1f;
        }

        /// <summary>
        /// The drawn bracket pair the head sits on: the marker ride's pair
        /// (<see cref="MarkerRideBracket"/>), moved inside
        /// the drawn range <c>[drawStart, drawEnd]</c>. A head at or before the first drawn
        /// sample reads that sample (fraction 0); one at or after the last drawn sample reads it
        /// (fraction 1). The partial leg draw keeps the ride's point inside the drawn range, so
        /// the move only changes the pair when the head lands exactly on the drawn start sample.
        /// False when the leg cannot be bracketed (fewer than two samples, no per-sample UTs of
        /// its own length, or an empty drawn range). Returns whether the pair was moved.
        /// </summary>
        internal static bool TryResolveDrawnHeadBracket(
            double[] recordedUTs, int pointCount, double headUT, int drawStart, int drawEnd,
            out int bracketIndex, out double fraction, out bool moved)
        {
            bracketIndex = -1;
            fraction = 0.0;
            moved = false;
            if (pointCount < 2 || recordedUTs == null || recordedUTs.Length != pointCount)
                return false;
            if (double.IsNaN(headUT) || double.IsInfinity(headUT))
                return false;
            if (drawStart < 0) drawStart = 0;
            if (drawEnd > pointCount - 1) drawEnd = pointCount - 1;
            if (drawEnd <= drawStart)
                return false;

            MarkerRideBracket(recordedUTs, pointCount, headUT, out int idx, out float _);
            double u0 = recordedUTs[idx];
            double u1 = recordedUTs[idx + 1];
            double frac = u1 > u0 ? (headUT - u0) / (u1 - u0) : 0.0;
            if (frac < 0.0) frac = 0.0; else if (frac > 1.0) frac = 1.0;

            if (idx < drawStart)
            {
                idx = drawStart;
                frac = 0.0;
                moved = true;
            }
            else if (idx + 1 > drawEnd)
            {
                idx = drawEnd - 1;
                frac = 1.0;
                moved = true;
            }
            bracketIndex = idx;
            fraction = frac;
            return true;
        }

        /// <summary>
        /// The conic anchor's rotation fraction for sample <paramref name="index"/>: its recorded
        /// UT's share of the leg span when the leg carries per-sample UTs of its own length and a
        /// positive span, else its index share; clamped to [0, 1]. The draw's conic anchor
        /// (<c>TryAnchorLegToConicSeam</c>) reads its per-point <c>Slerp(rotStart, rotEnd, frac)</c>
        /// input from here too, so the draw and the published head cannot drift on it.
        /// </summary>
        internal static double AnchorSlerpFraction(
            double[] recordedUTs, int pointCount, int index, double legStartUT, double legEndUT)
        {
            double span = legEndUT - legStartUT;
            bool haveUTs = recordedUTs != null && recordedUTs.Length == pointCount && span > 0.0
                && index >= 0 && index < pointCount;
            double frac = haveUTs
                ? (recordedUTs[index] - legStartUT) / span
                : (pointCount > 1 ? (double)index / (pointCount - 1) : 0.0);
            if (double.IsNaN(frac) || frac < 0.0) frac = 0.0;
            else if (frac > 1.0) frac = 1.0;
            return frac;
        }

        /// <summary>
        /// Whether the conic anchor accepts the leg, from rotation-invariant radii only (metres
        /// from the body centre): the leg's two end samples and the two bracketing conic points.
        /// Mirrors <c>TryAnchorLegToConicSeam</c>'s guards: a near-zero scaled vector is refused,
        /// then <see cref="SeamResidualTooLarge"/> on the radial
        /// residuals. <paramref name="inverseScale"/> is <c>ScaledSpace.InverseScaleFactor</c>.
        /// </summary>
        internal static bool AnchorAcceptsRadii(
            double legStartRadius, double legEndRadius,
            double conicStartRadius, double conicEndRadius, double inverseScale)
        {
            if (!IsFinitePositive(legStartRadius) || !IsFinitePositive(legEndRadius)
                || !IsFinitePositive(conicStartRadius) || !IsFinitePositive(conicEndRadius))
                return false;
            if (TooShortScaled(legStartRadius, inverseScale) || TooShortScaled(legEndRadius, inverseScale)
                || TooShortScaled(conicStartRadius, inverseScale) || TooShortScaled(conicEndRadius, inverseScale))
                return false;
            float residStartKm = (float)(Math.Abs(legStartRadius - conicStartRadius) / 1000.0);
            float residEndKm = (float)(Math.Abs(legEndRadius - conicEndRadius) / 1000.0);
            float legRadiusKm = (float)(legStartRadius / 1000.0);
            return !SeamResidualTooLarge(residStartKm, residEndKm, legRadiusKm);
        }

        private static bool IsFinitePositive(double v)
            => !double.IsNaN(v) && !double.IsInfinity(v) && v > 0.0;

        private static bool TooShortScaled(double radius, double inverseScale)
        {
            double s = radius * inverseScale;
            return s * s < AnchorMinScaledSqrMagnitude;
        }

        /// <summary>The body-fixed head: the straight chord between the two drawn samples (the
        /// line the draw strokes), at <paramref name="fraction"/>.</summary>
        internal static Vector3d LerpHead(Vector3d a, Vector3d b, double fraction)
        {
            if (fraction <= 0.0) return a;
            if (fraction >= 1.0) return b;
            return new Vector3d(
                a.x + (b.x - a.x) * fraction,
                a.y + (b.y - a.y) * fraction,
                a.z + (b.z - a.z) * fraction);
        }

        /// <summary>
        /// The anchored head: each bracket sample (its inertial re-capture, body-relative) turned
        /// by the anchor rotation at its own fraction, then the chord between them at
        /// <paramref name="fraction"/>. Mirrors the draw: <c>rot = Slerp(rotStart, rotEnd,
        /// frac_i)</c> per point, the chord between the two rotated points.
        /// </summary>
        internal static Vector3d AnchoredHead(
            Vector3d inertialA, double slerpFractionA,
            Vector3d inertialB, double slerpFractionB,
            HeadRotation rotStart, HeadRotation rotEnd, double fraction)
        {
            Vector3d a = Rotate(Slerp(rotStart, rotEnd, slerpFractionA), inertialA);
            Vector3d b = Rotate(Slerp(rotStart, rotEnd, slerpFractionB), inertialB);
            return LerpHead(a, b, fraction);
        }

        /// <summary>
        /// The shortest rotation taking the direction of <paramref name="from"/> to that of
        /// <paramref name="to"/> (Unity's <c>Quaternion.FromToRotation</c>). Identity for a zero
        /// vector or parallel directions; for opposite directions a half turn about an axis
        /// perpendicular to <paramref name="from"/>.
        /// </summary>
        internal static HeadRotation FromToRotation(Vector3d from, Vector3d to)
        {
            double lf = Math.Sqrt(from.x * from.x + from.y * from.y + from.z * from.z);
            double lt = Math.Sqrt(to.x * to.x + to.y * to.y + to.z * to.z);
            if (!(lf > 0.0) || !(lt > 0.0))
                return HeadRotation.Identity;
            double ax = from.x / lf, ay = from.y / lf, az = from.z / lf;
            double bx = to.x / lt, by = to.y / lt, bz = to.z / lt;
            double dot = ax * bx + ay * by + az * bz;
            if (dot >= 1.0 - 1e-15)
                return HeadRotation.Identity;
            if (dot <= -1.0 + 1e-12)
            {
                // Half turn: any axis perpendicular to `from`.
                double px = 0.0, py = -az, pz = ay; // from x (1,0,0)
                double pl = Math.Sqrt(py * py + pz * pz);
                if (pl < 1e-6)
                {
                    px = az; py = 0.0; pz = -ax; // from x (0,1,0)
                    pl = Math.Sqrt(px * px + pz * pz);
                }
                return new HeadRotation { X = px / pl, Y = py / pl, Z = pz / pl, W = 0.0 };
            }
            double cx = ay * bz - az * by;
            double cy = az * bx - ax * bz;
            double cz = ax * by - ay * bx;
            double s = Math.Sqrt((1.0 + dot) * 2.0);
            return Normalize(new HeadRotation { X = cx / s, Y = cy / s, Z = cz / s, W = s * 0.5 });
        }

        /// <summary>
        /// Unity's <c>Quaternion.Slerp</c>: <paramref name="t"/> clamped to [0, 1], the shorter
        /// way round (b negated when the dot is negative), the spherical blend below
        /// <see cref="UnitySlerpLinearDot"/> and the normalized linear blend at or above it.
        /// </summary>
        internal static HeadRotation Slerp(HeadRotation a, HeadRotation b, double t)
        {
            if (double.IsNaN(t) || t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
            double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            if (dot < 0.0)
            {
                dot = -dot;
                b = new HeadRotation { X = -b.X, Y = -b.Y, Z = -b.Z, W = -b.W };
            }
            if (dot < UnitySlerpLinearDot)
            {
                double angle = Math.Acos(dot);
                double inv = 1.0 / Math.Sin(angle);
                double wa = Math.Sin(angle * (1.0 - t)) * inv;
                double wb = Math.Sin(angle * t) * inv;
                return new HeadRotation
                {
                    X = a.X * wa + b.X * wb, Y = a.Y * wa + b.Y * wb,
                    Z = a.Z * wa + b.Z * wb, W = a.W * wa + b.W * wb,
                };
            }
            return Normalize(new HeadRotation
            {
                X = a.X + (b.X - a.X) * t, Y = a.Y + (b.Y - a.Y) * t,
                Z = a.Z + (b.Z - a.Z) * t, W = a.W + (b.W - a.W) * t,
            });
        }

        /// <summary><paramref name="v"/> turned by the unit rotation <paramref name="q"/>.</summary>
        internal static Vector3d Rotate(HeadRotation q, Vector3d v)
        {
            // v' = v + 2w (u x v) + 2 u x (u x v), u = (x, y, z).
            double tx = 2.0 * (q.Y * v.z - q.Z * v.y);
            double ty = 2.0 * (q.Z * v.x - q.X * v.z);
            double tz = 2.0 * (q.X * v.y - q.Y * v.x);
            return new Vector3d(
                v.x + q.W * tx + (q.Y * tz - q.Z * ty),
                v.y + q.W * ty + (q.Z * tx - q.X * tz),
                v.z + q.W * tz + (q.X * ty - q.Y * tx));
        }

        private static HeadRotation Normalize(HeadRotation q)
        {
            double l = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            if (!(l > 0.0)) return HeadRotation.Identity;
            return new HeadRotation { X = q.X / l, Y = q.Y / l, Z = q.Z / l, W = q.W / l };
        }

        /// <summary>
        /// What a reader gets from a stored entry: a point only when an entry exists, it is
        /// from <paramref name="frame"/> and it is <see cref="PolylineHeadState.OnLeg"/>. A
        /// stale entry is never handed out, whatever its state.
        /// </summary>
        internal static PolylineHeadRead ReadPublishedHead(
            bool found, PolylineHeadPoint entry, int frame, out PolylineHeadPoint head)
        {
            head = default(PolylineHeadPoint);
            if (!found || entry.State == PolylineHeadState.None)
                return PolylineHeadRead.NotPublished;
            if (entry.Frame != frame)
                return PolylineHeadRead.StaleFrame;
            switch (entry.State)
            {
                case PolylineHeadState.OnLeg:
                    head = entry;
                    return PolylineHeadRead.Point;
                case PolylineHeadState.NoLeg:
                    return PolylineHeadRead.NoLeg;
                default:
                    return PolylineHeadRead.NoSampleUTs;
            }
        }

        /// <summary>The read's log token. Pure.</summary>
        internal static string DescribeRead(PolylineHeadRead read)
        {
            switch (read)
            {
                case PolylineHeadRead.Point: return "point";
                case PolylineHeadRead.NotPublished: return "not-published";
                case PolylineHeadRead.StaleFrame: return "stale-frame";
                case PolylineHeadRead.NoLeg: return "no-leg";
                case PolylineHeadRead.NoSampleUTs: return "no-sample-uts";
                default: return read.ToString();
            }
        }
    }
}
