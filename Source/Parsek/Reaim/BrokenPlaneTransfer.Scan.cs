using System;

namespace Parsek.Reaim
{
    // The hinge scan of TryChooseHinge. A launch plan asks for thousands of scans of 171 directions and takes one direction
    // of each, so each is estimated first: the same conic from its plane geometry, its time equation started from the
    // direction before. An estimate only rules directions out, with room to spare; one that is not sure rules nothing out.
    // Whatever is chosen or compared comes from TrySolve.
    internal static partial class BrokenPlaneTransfer
    {
        // How far an estimated corner may be off. Over every flight of the loop tables it was 1.3e-7 degrees at most.
        private const double RoomDeg = 0.01;
        private const double RoomOfTime = 1e-5; // of the flight time
        private const double Hair = 1e-9;

        /// <summary>Test-only: every direction of a scan is solved, as if nothing were known of it beforehand.</summary>
        internal static bool SolvesAllForTesting;

        /// <summary>Scans begun since the start, the kept ones not counted.</summary>
        internal static int ScansSolved { get; private set; }

        /// <summary>Directions solved since the start.</summary>
        internal static int DirectionsSolved { get; private set; }

        private struct Direction
        {
            public Vector3d HingeDir;
            public Legs Legs;
            public bool Asked, Solves;
            /// <summary>Surely no leg goes through it.</summary>
            public bool IsOut;
            public bool IsEstimated;
            // The estimate: the bend, the arrival velocity, and the conic for the time to the hinge.
            public double BendDeg, ECos, ESin, H, Sweep;
            public Vector3d V2;
        }

        // The directions of one scan, in the scan's order, and the terms it was begun for. A window asks for the same one up
        // to six times (its arrival alone, then with its departure, for each way in it tries); only the entry latitude and the
        // latest fold differ.
        private sealed class Scan
        {
            internal (ITransferSolver Solver, double Mu, Vector3d R1, Vector3d R2, double Seconds, Vector3d Normal, bool MayLeave) Terms;
            internal readonly Direction[] At = new Direction[(int)((MaxArcDeg - MinArcDeg) / ScanStepDeg) + 1];
            internal readonly double[] AtBest = new double[(int)((MaxArcDeg - MinArcDeg) / ScanStepDeg) + 1];
            internal int Count;
        }

        private const int MostScans = 8;
        private static readonly Scan[] scans = new Scan[MostScans];
        private static int nextScan;

        private static Scan ScanOf(ITransferSolver solver, double mu, Vector3d r1, Vector3d r2, double tofSeconds,
            Vector3d sweepNormal, bool mayLeave)
        {
            for (int i = 0; i < MostScans; i++)
                if (scans[i] != null && IsFor(scans[i], solver, mu, r1, r2, tofSeconds, sweepNormal, mayLeave))
                    return scans[i];
            Scan scan = scans[nextScan] ?? new Scan();
            scans[nextScan] = null; // not found again half made
            ScansSolved++;
            scan.Terms = (solver, mu, r1, r2, tofSeconds, sweepNormal, mayLeave);
            scan.Count = 0;
            if (TryUnit(sweepNormal, out Vector3d axis)
                && TryUnit(r1 - axis * Vector3d.Dot(r1, axis), out Vector3d start))
            {
                // What another solver answers is not known.
                bool estimates = solver is UvLambertTransferSolver && mu > 0.0 && tofSeconds > 0.0;
                double z = 0.0;
                for (double deg = MinArcDeg; deg <= MaxArcDeg; deg += ScanStepDeg)
                {
                    double rad = deg * Math.PI / 180.0;
                    scan.At[scan.Count] = new Direction { HingeDir = Rotate(start, axis, Math.Cos(rad), Math.Sin(rad)) };
                    if (estimates)
                        Estimate(scan, ref scan.At[scan.Count], axis, ref z);
                    scan.Count++;
                }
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

        // The leg through one direction, solved once.
        private static bool TrySolve(Scan scan, int i, out Legs legs)
        {
            ref Direction d = ref scan.At[i];
            if (!d.Asked)
            {
                d.Asked = true;
                DirectionsSolved++;
                double secondArcDeg = ArcDeg(d.HingeDir, scan.Terms.R2);
                d.Solves = secondArcDeg >= MinArcDeg && secondArcDeg <= MaxArcDeg
                    && TrySolve(scan.Terms.Solver, scan.Terms.Mu, scan.Terms.R1, scan.Terms.R2, scan.Terms.Seconds, scan.Terms.Normal,
                        d.HingeDir, out d.Legs, scan.Terms.MayLeave);
            }
            legs = d.Legs;
            return d.Solves;
        }

        // Begins a round of TryNext for an arrival: the least the larger corner of each direction can be.
        private static void Ask(Scan scan, Vector3d targetVel, double entryLatitudeDeg)
        {
            for (int i = 0; i < scan.Count; i++)
            {
                ref Direction d = ref scan.At[i];
                scan.AtBest[i] = d.IsOut && !SolvesAllForTesting ? double.PositiveInfinity : double.NegativeInfinity;
                if (!d.IsEstimated || SolvesAllForTesting)
                    continue;
                Vector3d comesIn = d.V2 - targetVel;
                if (!(comesIn.sqrMagnitude > 1e-4 * d.V2.sqrMagnitude))
                    continue; // next to no speed left: its direction is mostly rounding
                double atBest = Math.Max(d.BendDeg, Math.Abs(LatitudeDeg(comesIn) - entryLatitudeDeg)) - RoomDeg;
                if (!double.IsNaN(atBest))
                    scan.AtBest[i] = atBest;
            }
        }

        // The direction that can be best of those not handed out in this round, the earliest of equal ones.
        private static bool TryNext(Scan scan, out int i, out double atBest)
        {
            i = -1;
            atBest = double.PositiveInfinity;
            for (int k = 0; k < scan.Count; k++)
                if (scan.AtBest[k] < atBest)
                {
                    atBest = scan.AtBest[k];
                    i = k;
                }
            if (i < 0)
                return false;
            scan.AtBest[i] = double.PositiveInfinity;
            return true;
        }

        // True when the leg surely comes by the direction before or after these times.
        private static bool IsSurelyOutside(Scan scan, int i, double earliest, double latest)
        {
            ref Direction d = ref scan.At[i];
            if (d.Asked || !d.IsEstimated || SolvesAllForTesting)
                return false;
            double mu = scan.Terms.Mu, ecc = Math.Sqrt(d.ECos * d.ECos + d.ESin * d.ESin);
            double from = Math.Atan2(d.ESin, d.ECos), sma = d.H * d.H / mu / (1.0 - ecc * ecc);
            double seconds = (MeanAnomaly(from + d.Sweep, ecc) - MeanAnomaly(from, ecc)) * Math.Sqrt(Math.Abs(sma * sma * sma) / mu);
            double room = RoomOfTime * scan.Terms.Seconds;
            return seconds < earliest - room || seconds > latest + room; // false on NaN
        }

        // Each test leaves a direction that is near the edge of being refused, or whose numbers are mostly rounding,
        // without an estimate. z is the root of the direction before, and then of this one.
        private static void Estimate(Scan scan, ref Direction d, Vector3d axis, ref double z)
        {
            double r1 = scan.Terms.R1.magnitude, r2 = scan.Terms.R2.magnitude, mu = scan.Terms.Mu;
            Vector3d a = scan.Terms.R1 / r1, b = scan.Terms.R2 / r2;
            Vector3d up1 = Vector3d.Cross(a, d.HingeDir), up2 = Vector3d.Cross(d.HingeDir, b);
            double sin1 = up1.magnitude, cos1 = Vector3d.Dot(a, d.HingeDir), sin2 = up2.magnitude, cos2 = Vector3d.Dot(d.HingeDir, b);
            double shortest = Math.Sin(MinArcDeg * Math.PI / 180.0); // and of the longest arc
            if (sin2 < shortest - Hair)
            {
                d.IsOut = true;
                return;
            }
            if (!(sin2 > shortest + Hair) || !(sin1 > 0.02)) // the limit there is half a degree
                return;
            up1 /= sin1;
            up2 /= sin2;
            double with1 = Vector3d.Dot(up1, axis), with2 = Vector3d.Dot(up2, axis);
            if (with1 < -Hair || with2 < -Hair)
            {
                d.IsOut = true;
                return;
            }
            if (!(with1 > Hair && with2 > Hair))
                return;

            // The unfolded leg: one plane conic over both arcs.
            double cos = cos1 * cos2 - sin1 * sin2, sin = sin1 * cos2 + cos1 * sin2;
            if (!(1.0 + cos > 1e-6)) // half a lap
                return;
            double A = Math.Sign(sin) * Math.Sqrt(r1 * r2 * (1.0 + cos)), wanted = Math.Sqrt(mu) * scan.Terms.Seconds;
            if (!TryRoot(ref z, r1, r2, A, wanted) && !TryRoot(ref z, r1, r2, A, wanted))
                return;
            if (!(Math.Abs(z) > 1e-4) || !(z > -100.0) || !(z < 39.0)) // a parabola; the ends of the solver's range
                return;
            double y = r1 + r2 + A * (z * UvLambert.StumpffS(z) - 1.0) / Math.Sqrt(UvLambert.StumpffC(z));
            double g = A * Math.Sqrt(y / mu);
            double outward1 = (r2 * cos - r1 + y) / g, h = r1 * r2 * sin / g;
            double eCos = h * h / (mu * r1) - 1.0, eSin = outward1 * h / mu, ecc2 = eCos * eCos + eSin * eSin;
            if (z < 0.0 && ecc2 > 1.0 + 1e-4 && !scan.Terms.MayLeave)
            {
                d.IsOut = true;
                return;
            }
            if (!(z > 0.0 ? ecc2 < 1.0 - 1e-4 : ecc2 > 1.0 + 1e-4))
                return;
            // The speed across and outward at the hinge, over mu / h.
            double across = 1.0 + eCos * cos1 - eSin * sin1, outward = eSin * cos1 + eCos * sin1;
            double speed2 = across * across + outward * outward;
            if (!(across > 1e-6) || !(speed2 > 1e-6))
                return;
            double halfFold = Math.Sqrt(Math.Max(0.0, 0.5 * (1.0 - Vector3d.Dot(up1, up2))));
            d.BendDeg = 2.0 * Math.Asin(Math.Min(1.0, halfFold * across / Math.Sqrt(speed2))) * 180.0 / Math.PI;
            d.V2 = b * ((r2 - y - r1 * cos) / g) + Vector3d.Cross(up2, b) * (r1 * sin / g);
            d.ECos = eCos;
            d.ESin = eSin;
            d.H = h;
            d.Sweep = Math.Atan2(sin1, cos1);
            d.IsEstimated = true;
        }

        // Newton on the logarithm of the flight time from the z given, which a neighbour's root is close to. False leaves
        // z at 0, for a second try from there. A short step alone is no root: on an arc under half a lap the time comes to
        // nothing at a lowest z, and beside it so does the step.
        internal static bool TryRoot(ref double z, double r1, double r2, double A, double wanted)
        {
            for (int i = 0; i < 12; i++)
            {
                double time = UvLambert.TimeAndSlope(z, r1, r2, A, out double slope);
                double off = Math.Log(time / wanted), step = time > 0.0 ? time * off / slope : double.NaN;
                z -= step;
                if (Math.Abs(step) < 1e-5 && Math.Abs(off) < 1e-3)
                    return true; // what is left is about its square
                if (!(Math.Abs(step) < 100.0) || !(z < UvLambert.Fallback.BracketUpperZ))
                    break;
            }
            z = 0.0;
            return false;
        }
    }
}
