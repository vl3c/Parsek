using System;
using System.Collections.Generic;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>One recorded coast of a ship between two instants, and how one is made anew between two places
    /// (<see cref="StationApproachCoast"/>, <see cref="WayDownCoast"/>). In the stored element frame. Pure.</summary>
    internal struct ShipCoast
    {
        // Two recorded orbits that meet closer than this are one coast.
        private const double SameCoastMeters = 500.0;
        private const double SameCoastMetersPerSecond = 0.5;
        private const double SolvedMeters = 0.01;
        // Far from the middle of its body a place is no finer than this share of the distance: round the Sun it is a metre or two.
        private const double SolvedShare = 1e-10;
        private const int SolverSteps = 20;

        internal double StartUT, EndUT;
        /// <summary>The orbit it begins on, and the one it ends on.</summary>
        internal TwoBodyOrbit First, Last;

        /// <summary>The orbits round the body between two recorded instants, one orbit cut by changes of warp as one.
        /// Pure.</summary>
        internal static List<ShipCoast> ReadCoasts(
            IReadOnlyList<OrbitSegment> segments, string bodyName, double mu, double fromUT, double untilUT)
        {
            var sorted = new List<OrbitSegment>(segments);
            sorted.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            var coasts = new List<ShipCoast>();
            foreach (OrbitSegment s in sorted)
            {
                double start = Math.Max(s.startUT, fromUT), end = Math.Min(s.endUT, untilUT);
                if (!(end > start) || !string.Equals(s.bodyName, bodyName, StringComparison.Ordinal)
                    || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit orbit))
                    continue;
                if (coasts.Count > 0)
                {
                    ShipCoast last = coasts[coasts.Count - 1];
                    if (start < last.EndUT)
                        start = last.EndUT;
                    if (!(end > start))
                        continue;
                    last.Last.GetStateAtUT(start, out Vector3d p, out Vector3d v);
                    orbit.GetStateAtUT(start, out Vector3d q, out Vector3d w);
                    if ((p - q).magnitude < SameCoastMeters && (v - w).magnitude < SameCoastMetersPerSecond)
                    {
                        last.EndUT = end;
                        last.Last = orbit;
                        coasts[coasts.Count - 1] = last;
                        continue;
                    }
                }
                coasts.Add(new ShipCoast { StartUT = start, EndUT = end, First = orbit, Last = orbit });
            }
            return coasts;
        }

        /// <summary>Aims a coast that starts at <paramref name="p0"/> with about velocity <paramref name="v0"/> so that it
        /// is at <paramref name="p1"/> at the end: the change of the start velocity is searched from the recorded one,
        /// so a coast of several laps stays the same one. What it may cost, both ends together, is
        /// <paramref name="mostMetersPerSecond"/> (<see cref="SpeedLimits.Aiming"/>). Pure.</summary>
        internal static bool TryAim(
            Vector3d p0, Vector3d v0, double startUT, Vector3d p1, double endUT, double mu, double mostMetersPerSecond,
            out TwoBodyOrbit orbit)
        {
            orbit = default(TwoBodyOrbit);
            const double h = 0.01;
            Vector3d v = v0;
            double nearest = double.PositiveInfinity;
            for (int step = 0; step < SolverSteps; step++)
            {
                if (!TryEnd(p0, v, startUT, endUT, mu, out orbit, out Vector3d end))
                    return false;
                Vector3d miss = p1 - end;
                if (miss.magnitude <= SolvedMeters)
                    return true;
                if (miss.magnitude <= p1.magnitude * SolvedShare && !(miss.magnitude < 0.5 * nearest))
                    return true;
                nearest = Math.Min(nearest, miss.magnitude);
                if (!TryEnd(p0, v + new Vector3d(h, 0, 0), startUT, endUT, mu, out _, out Vector3d ex)
                    || !TryEnd(p0, v + new Vector3d(0, h, 0), startUT, endUT, mu, out _, out Vector3d ey)
                    || !TryEnd(p0, v + new Vector3d(0, 0, h), startUT, endUT, mu, out _, out Vector3d ez))
                    return false;
                Vector3d a = (ex - end) / h, b = (ey - end) / h, c = (ez - end) / h;
                double det = Vector3d.Dot(a, Vector3d.Cross(b, c));
                if (!(Math.Abs(det) > 0.0))
                    return false;
                v += new Vector3d(
                    Vector3d.Dot(miss, Vector3d.Cross(b, c)) / det,
                    Vector3d.Dot(a, Vector3d.Cross(miss, c)) / det,
                    Vector3d.Dot(a, Vector3d.Cross(b, miss)) / det);
                if (!((v - v0).magnitude <= 2.0 * mostMetersPerSecond))
                    return false;
            }
            return false;
        }

        private static bool TryEnd(
            Vector3d p0, Vector3d v, double startUT, double endUT, double mu, out TwoBodyOrbit orbit, out Vector3d end)
        {
            end = default(Vector3d);
            if (!TwoBodyOrbit.TryCreate(p0, v, mu, startUT, out orbit))
                return false;
            end = orbit.GetPositionAtUT(endUT);
            return !double.IsNaN(end.x + end.y + end.z);
        }
    }
}
