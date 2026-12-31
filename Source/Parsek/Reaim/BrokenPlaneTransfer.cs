using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// PURE maths of a broken-plane transfer (plan docs/dev/plans/plan-reaim-transfer-plane.md, todo
    /// REAIM-TRANSFER-PLANE-KINK). <see cref="OrbitArrivalTurn.SolveShell"/> calls it where
    /// <see cref="OrbitArrivalTurn.ShippedFoldPolicy"/> allows a fold.
    ///
    /// <para>One Lambert conic from r1 to r2 lies in the plane those two points span, which near a
    /// 180 degree sweep stands steeply on the planets' planes. Here the leg is two arcs of ONE planar
    /// conic folded about the line from the parent through a hinge direction p: the first arc in
    /// plane(r1, p), the second in plane(p, r2). The planar conic sweeps angle(r1, p) + angle(p, r2)
    /// in the given time of flight, so both ends, both instants and the sizes of both velocities at
    /// the hinge are exact, and the only new thing is a corner of <see cref="Legs.BendDeg"/> there.
    /// With p in the launch body's orbit plane the first arc leaves in that plane.</para>
    ///
    /// <para>The frame is whatever the caller's vectors use: every handedness is taken from
    /// <c>sweepNormal</c>, the axis the leg sweeps positively about (launch position x launch
    /// velocity for a prograde transfer, its negative for a retrograde one).</para>
    /// </summary>
    internal static class BrokenPlaneTransfer
    {
        /// <summary>The hinge scan's step round the launch plane, and the smallest and largest
        /// angle either arc of a chosen hinge may sweep.</summary>
        internal const double ScanStepDeg = 1.0;
        internal const double MinArcDeg = 5.0;
        internal const double MaxArcDeg = 175.0;

        /// <summary>A given hinge is refused only when an arc comes this close to 0 or 180 degrees
        /// (its plane is then not defined). Wider than the scan's limits, so moving the ends onto
        /// their SOI shells cannot refuse a hinge the scan chose.</summary>
        internal const double ArcToleranceDeg = 0.5;

        /// <summary>The chosen hinge stays this fraction of the flight away from both ends, so the
        /// corner is in the coast. With <see cref="MinArcDeg"/> it kept every measured corner about
        /// 2 SOI radii or more from both planets; a wider margin leaves larger arrival kinks (Moho 45 degrees
        /// at 0.1, 16 at 0.02).</summary>
        internal const double EndMarginFraction = 0.02;

        internal struct Legs
        {
            public Vector3d V1, V2;
            /// <summary>Position on the hinge, and the velocity on the first and second arc there.</summary>
            public Vector3d HingePos, HingeVelIn, HingeVelOut;
            /// <summary>Seconds from r1 to the hinge.</summary>
            public double HingeSeconds;
            /// <summary>Angle between the two velocities at the hinge.</summary>
            public double BendDeg;
        }

        internal struct Choice
        {
            public Vector3d HingeDir;
            public Legs Legs;
            /// <summary>The up/down angle the arrival turn cannot remove: |latitude of the arrival
            /// v-infinity - recorded entry latitude|.</summary>
            public double ArrivalKinkDeg;
        }

        // Turns v by the right-hand rule about the unit axis, by the angle whose cosine and sine
        // are given (Rodrigues).
        private static Vector3d Rotate(Vector3d v, Vector3d axis, double cos, double sin)
        {
            return v * cos + Vector3d.Cross(axis, v) * sin + axis * (Vector3d.Dot(axis, v) * (1.0 - cos));
        }

        private static bool TryUnit(Vector3d v, out Vector3d unit)
        {
            double m = v.magnitude;
            bool ok = m > 0.0 && !double.IsInfinity(m); // false on NaN
            unit = ok ? v / m : Vector3d.zero;
            return ok;
        }

        private static double ArcDeg(Vector3d a, Vector3d b)
        {
            return Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b)) * 180.0 / Math.PI;
        }

        // Latitude above the equator (pole +Y, as OrbitArrivalTurn.TryBearing reads it); NaN for a
        // zero vector.
        private static double LatitudeDeg(Vector3d v)
        {
            return Math.Asin(v.y / v.magnitude) * 180.0 / Math.PI;
        }

        // Unit normal of plane(a, b) for the arc that sweeps under 180 degrees from a to b, and that
        // sweep; false when the arc runs against sweepNormal or its plane is not defined.
        private static bool TryArc(Vector3d a, Vector3d b, Vector3d sweepNormal, out Vector3d normal, out double sweep)
        {
            Vector3d cross = Vector3d.Cross(a, b);
            sweep = Math.Atan2(cross.magnitude, Vector3d.Dot(a, b));
            return TryUnit(cross, out normal)
                && Vector3d.Dot(normal, sweepNormal) > 0.0
                && sweep >= ArcToleranceDeg * Math.PI / 180.0
                && sweep <= (180.0 - ArcToleranceDeg) * Math.PI / 180.0;
        }

        /// <summary>
        /// Solves the folded leg through the hinge direction <paramref name="hingeDir"/>. False when
        /// an arc is degenerate or runs backwards, or the planar solve fails or gives a path that may not be flown.
        /// Pure.
        /// </summary>
        internal static bool TrySolve(ITransferSolver solver, double mu, Vector3d r1, Vector3d r2,
            double tofSeconds, Vector3d sweepNormal, Vector3d hingeDir, out Legs legs, bool mayLeave = false)
        {
            legs = default(Legs);
            if (solver == null || !(mu > 0.0) || !(tofSeconds > 0.0)
                || !TryUnit(r1, out Vector3d a) || !TryUnit(r2, out Vector3d b) || !TryUnit(hingeDir, out Vector3d p)
                || !TryArc(a, p, sweepNormal, out Vector3d n1, out double sweep1)
                || !TryArc(p, b, sweepNormal, out Vector3d n2, out double sweep2))
                return false;

            // Unfold: r2 turned about the hinge line into the first arc's plane.
            double cosFold = Vector3d.Dot(n1, n2);
            double sinFold = Vector3d.Dot(Vector3d.Cross(n1, n2), p);
            Vector3d r2Flat = Rotate(r2, p, cosFold, -sinFold);
            if (!solver.Solve(mu, r1, r2Flat, tofSeconds, true, n1, out Vector3d v1, out Vector3d v2Flat))
                return false;

            // The planar conic's shape from its state at r1, then its state at the hinge.
            double r1m = r1.magnitude;
            double h = Vector3d.Dot(Vector3d.Cross(r1, v1), n1);
            double semiLatus = h * h / mu;
            double eCos = semiLatus / r1m - 1.0;
            double eSin = Vector3d.Dot(v1, a) * h / mu;
            double ecc = Math.Sqrt(eCos * eCos + eSin * eSin);
            if (!(h > 0.0) || !ReaimTransferSynthesizer.IsSaneTransferConic(ecc, semiLatus / (1.0 - ecc * ecc), mayLeave))
                return false;
            double nu1 = Math.Atan2(eSin, eCos), nu = nu1 + sweep1;
            double rHinge = semiLatus / (1.0 + ecc * Math.Cos(nu));
            double vRadial = mu / h * ecc * Math.Sin(nu), vAcross = h / rHinge;
            double sma = semiLatus / (1.0 - ecc * ecc);
            double seconds = (MeanAnomaly(nu, ecc) - MeanAnomaly(nu1, ecc)) * Math.Sqrt(Math.Abs(sma * sma * sma) / mu);
            if (!(seconds > 0.0) || !(seconds < tofSeconds))
                return false;

            legs.V1 = v1;
            legs.V2 = Rotate(v2Flat, p, cosFold, sinFold);
            legs.HingePos = p * rHinge;
            legs.HingeVelIn = p * vRadial + Vector3d.Cross(n1, p) * vAcross;
            legs.HingeVelOut = p * vRadial + Vector3d.Cross(n2, p) * vAcross;
            legs.HingeSeconds = seconds;
            double speed2 = vRadial * vRadial + vAcross * vAcross;
            double halfChord = 0.5 * (legs.HingeVelOut - legs.HingeVelIn).magnitude / Math.Sqrt(speed2);
            legs.BendDeg = 2.0 * Math.Asin(Math.Min(1.0, halfChord)) * 180.0 / Math.PI;
            return true;
        }

        // Mean anomaly at true anomaly nu, continuous through whole turns.
        private static double MeanAnomaly(double nu, double ecc)
        {
            double turns = Math.Floor((nu + Math.PI) / (2.0 * Math.PI));
            double w = nu - turns * 2.0 * Math.PI;
            if (ecc > 1.0)
            {
                double f = Math.Sqrt((ecc - 1.0) / (ecc + 1.0)) * Math.Tan(w / 2.0);
                double open = Math.Log((1.0 + f) / (1.0 - f)); // NaN past the asymptote, which no caller accepts
                return ecc * Math.Sinh(open) - open;
            }
            double e = 2.0 * Math.Atan2(Math.Sqrt(1.0 - ecc) * Math.Sin(w / 2.0), Math.Sqrt(1.0 + ecc) * Math.Cos(w / 2.0));
            return e - ecc * Math.Sin(e) + turns * 2.0 * Math.PI;
        }

        /// <summary>
        /// Picks the hinge: a scan of the launch body's orbit plane from r1 in
        /// <see cref="ScanStepDeg"/> steps, keeping the direction whose larger one of the mid-course
        /// corner and the arrival kink is smallest (the earlier one on a tie). <paramref
        /// name="entryLatitudeDeg"/> is the recorded entry velocity's latitude above the target's
        /// equator. A caller that then moves r1 and r2 onto their SOI shells keeps the direction and
        /// solves again (<see cref="TrySolve"/> has no end margin and wider arc
        /// limits): the hinge cannot hop between passes. No hinge later than <paramref
        /// name="latestSeconds"/> after the start, less the same margin. Pure.
        /// </summary>
        internal static bool TryChooseHinge(ITransferSolver solver, double mu, Vector3d r1, Vector3d r2,
            double tofSeconds, Vector3d sweepNormal, Vector3d targetVel, double entryLatitudeDeg, out Choice choice,
            double latestSeconds = double.PositiveInfinity, bool mayLeave = false)
        {
            choice = default(Choice);
            Scan scan = ScanOf(solver, mu, r1, r2, tofSeconds, sweepNormal, mayLeave);
            double best = double.PositiveInfinity;
            for (int i = 0; i < scan.Count; i++)
            {
                Legs legs = scan.Solved[i].Legs;
                if (legs.HingeSeconds < EndMarginFraction * tofSeconds
                    || legs.HingeSeconds > Math.Min(tofSeconds, latestSeconds) - EndMarginFraction * tofSeconds)
                    continue;
                double kink = Math.Abs(LatitudeDeg(legs.V2 - targetVel) - entryLatitudeDeg);
                double worst = Math.Max(legs.BendDeg, kink);
                if (!(worst < best))
                    continue;
                best = worst;
                choice.HingeDir = scan.Solved[i].HingeDir;
                choice.Legs = legs;
                choice.ArrivalKinkDeg = kink;
            }
            return best < double.PositiveInfinity;
        }

        // Every direction of one scan that solves, in the scan's order, and the terms it was solved for. A window asks for
        // the same one up to six times (its arrival alone, then with its departure, for each way in it tries); only the
        // entry latitude and the latest fold differ, and those are asked of the solved legs.
        private sealed class Scan
        {
            internal (ITransferSolver, double, Vector3d, Vector3d, double, Vector3d, bool) Terms;
            internal readonly (Vector3d HingeDir, Legs Legs)[] Solved
                = new (Vector3d, Legs)[(int)((MaxArcDeg - MinArcDeg) / ScanStepDeg) + 1];
            internal int Count;
        }

        private const int MostScans = 8;
        private static readonly Scan[] scans = new Scan[MostScans];
        private static int nextScan;

        /// <summary>Scans solved since the start, the kept ones not counted.</summary>
        internal static int ScansSolved { get; private set; }

        private static Scan ScanOf(ITransferSolver solver, double mu, Vector3d r1, Vector3d r2, double tofSeconds,
            Vector3d sweepNormal, bool mayLeave)
        {
            for (int i = 0; i < MostScans; i++)
                if (scans[i] != null && IsFor(scans[i], solver, mu, r1, r2, tofSeconds, sweepNormal, mayLeave))
                    return scans[i];
            Scan scan = scans[nextScan] ?? new Scan();
            scans[nextScan] = null; // not found again half solved
            ScansSolved++;
            scan.Terms = (solver, mu, r1, r2, tofSeconds, sweepNormal, mayLeave);
            scan.Count = 0;
            if (TryUnit(sweepNormal, out Vector3d axis)
                && TryUnit(r1 - axis * Vector3d.Dot(r1, axis), out Vector3d start))
                for (double deg = MinArcDeg; deg <= MaxArcDeg; deg += ScanStepDeg)
                {
                    double rad = deg * Math.PI / 180.0;
                    Vector3d p = Rotate(start, axis, Math.Cos(rad), Math.Sin(rad));
                    double secondArcDeg = ArcDeg(p, r2);
                    if (secondArcDeg >= MinArcDeg && secondArcDeg <= MaxArcDeg
                        && TrySolve(solver, mu, r1, r2, tofSeconds, sweepNormal, p, out Legs legs, mayLeave))
                        scan.Solved[scan.Count++] = (p, legs);
                }
            scans[nextScan] = scan;
            nextScan = (nextScan + 1) % MostScans;
            return scan;
        }

        // By equal terms to the last bit, so a kept scan answers as a new one would.
        private static bool IsFor(Scan scan, ITransferSolver solver, double mu, Vector3d r1, Vector3d r2, double tofSeconds,
            Vector3d sweepNormal, bool mayLeave)
        {
            (ITransferSolver by, double m, Vector3d a, Vector3d b, double seconds, Vector3d n, bool leaves) = scan.Terms;
            return ReferenceEquals(by, solver) && m == mu && seconds == tofSeconds && leaves == mayLeave
                && a == r1 && b == r2 && n == sweepNormal;
        }
    }
}
