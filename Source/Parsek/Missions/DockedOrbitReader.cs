using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One docked wait's recorded orbit: the pair's lap, and the longest unbroken stretch on
    /// rails on one orbit, where whole laps may be repeated or left out. NaN where not read.</summary>
    internal struct DockedOrbit
    {
        public double PeriodSeconds;
        public double StartUT;
        public double EndUT;
        /// <summary>One lap of the stretch, from its longest recorded piece.</summary>
        public double LapSeconds;
        /// <summary>The middle of that piece, where the pair follows one stored orbit.</summary>
        public double HoldUT;

        internal static readonly DockedOrbit None = new DockedOrbit
        {
            PeriodSeconds = double.NaN, StartUT = double.NaN, EndUT = double.NaN, LapSeconds = double.NaN, HoldUT = double.NaN,
        };
    }

    /// <summary>
    /// Reads the orbit of a docked pair from its recorded orbit segments: for the docked stays of a
    /// supply route (RouteDockedStays) and for the wait of a looped mission that flies on from its
    /// destination (MissionLoopUnitBuilder.StationLoop.cs). Recording data only.
    /// </summary>
    internal static class DockedOrbitReader
    {
        internal const string PiecesDisagree = "pieces-disagree";
        internal const string NoOrbitData = "no-orbit-data";
        internal const string OrbitNotClosed = "orbit-not-closed";
        internal const string PeriodUnknown = "period-unknown";
        internal const string LookupFailed = "body-lookup-failed";

        /// <summary>UT slack for the wait's ends; a physics frame is 0.02 s.</summary>
        internal const double BoundaryEpsilonSeconds = 1e-3;

        /// <summary>Two orbit pieces of one stay agree when their semi-major axes differ by
        /// at most this fraction (the re-aim loiter compressor's same-orbit tolerance).</summary>
        internal const double SameOrbitRelTolerance = 0.001;

        /// <summary>Two on-rails pieces are one orbit when their semi-major axes differ by at
        /// most this fraction. Tighter than <see cref="SameOrbitRelTolerance"/> because the lap
        /// is multiplied by the number of laps left out: 1e-5 is about 0.03 s a lap in low
        /// Kerbin orbit.</summary>
        internal const double OneOrbitRelTolerance = 1e-5;

        /// <summary>Two on-rails pieces are one stretch when at most this many seconds lie
        /// between them (the recorder closes and reopens a segment at a save or a checkpoint).</summary>
        internal const double OnRailsJoinSeconds = 1.0;

        /// <summary>The combined vessel's recording, cut by the optimizer or not:
        /// <paramref name="carrier"/> and its chain siblings (same chain, same branch). Pure.</summary>
        internal static List<Recording> PiecesOf(IDictionary<string, Recording> recordings, Recording carrier)
        {
            var pieces = new List<Recording>();
            if (carrier == null)
                return pieces;
            pieces.Add(carrier);
            if (recordings == null || string.IsNullOrEmpty(carrier.ChainId))
                return pieces;
            foreach (Recording rec in recordings.Values)
            {
                if (rec == null || ReferenceEquals(rec, carrier) || rec.ChainBranch != carrier.ChainBranch
                    || !string.Equals(rec.ChainId, carrier.ChainId, StringComparison.Ordinal))
                    continue;
                pieces.Add(rec);
            }
            return pieces;
        }

        /// <summary>
        /// The docked combined vessel's orbit from the recorded segments of <paramref name="pieces"/>
        /// between <paramref name="dockUT"/> and <paramref name="undockUT"/> (the flat list and the
        /// checkpoint sections, never point velocities). Null on success, else the reason. Pure.
        /// </summary>
        internal static string Read(
            List<Recording> pieces, double dockUT, double undockUT, string bodyName,
            Func<string, double> bodyGravParameter, out DockedOrbit orbit)
        {
            orbit = DockedOrbit.None;
            var segments = new List<OrbitSegment>();
            for (int p = 0; p < pieces.Count; p++)
                CollectSegmentsInside(pieces[p], dockUT, undockUT, segments);
            if (segments.Count == 0)
                return NoOrbitData;
            if (!TryLookup(bodyGravParameter, bodyName, out double mu))
                return LookupFailed;
            double firstA = double.NaN;
            double period = double.NaN;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (!string.Equals(seg.bodyName, bodyName, StringComparison.Ordinal))
                    return PiecesDisagree;
                if (!IsFinite(mu) || mu <= 0.0)
                    return PeriodUnknown;
                double segPeriod = OrbitalPeriod(seg.semiMajorAxis, mu);
                if (double.IsNaN(segPeriod) || !(seg.eccentricity < 1.0))
                    return OrbitNotClosed;
                if (double.IsNaN(firstA))
                {
                    firstA = seg.semiMajorAxis;
                    period = segPeriod;
                }
                else if (Math.Abs(seg.semiMajorAxis - firstA) / Math.Max(1.0, Math.Abs(firstA)) > SameOrbitRelTolerance)
                {
                    return PiecesDisagree;
                }
            }
            orbit.PeriodSeconds = period;
            ReadOnRailsStretch(segments, dockUT, undockUT, mu, ref orbit);
            return null;
        }

        // The longest unbroken stretch on one orbit among the wait's recorded segments (the
        // flat list and the checkpoint sections may hold the same piece twice), clipped to the
        // wait. Its lap comes from its longest piece.
        private static void ReadOnRailsStretch(
            List<OrbitSegment> segments, double dockUT, double undockUT, double mu, ref DockedOrbit orbit)
        {
            segments.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            double best = 0.0;
            int i = 0;
            while (i < segments.Count)
            {
                double start = Math.Max(segments[i].startUT, dockUT);
                double end = Math.Min(segments[i].endUT, undockUT);
                double sma = segments[i].semiMajorAxis;
                double longestPiece = end - start;
                double holdUT = start + longestPiece / 2.0;
                double lapSma = sma;
                int j = i + 1;
                for (; j < segments.Count; j++)
                {
                    if (segments[j].startUT > end + OnRailsJoinSeconds
                        || Math.Abs(segments[j].semiMajorAxis - sma) > OneOrbitRelTolerance * Math.Abs(sma))
                        break;
                    double pieceEnd = Math.Min(segments[j].endUT, undockUT);
                    double piece = pieceEnd - segments[j].startUT;
                    if (piece > longestPiece)
                    {
                        longestPiece = piece;
                        holdUT = segments[j].startUT + piece / 2.0;
                        lapSma = segments[j].semiMajorAxis;
                    }
                    end = Math.Max(end, pieceEnd);
                }
                if (end - start > best)
                {
                    best = end - start;
                    orbit.StartUT = start;
                    orbit.EndUT = end;
                    orbit.LapSeconds = OrbitalPeriod(lapSma, mu);
                    orbit.HoldUT = holdUT;
                }
                i = j;
            }
        }

        private static void CollectSegmentsInside(Recording rec, double dockUT, double undockUT, List<OrbitSegment> into)
        {
            double from = dockUT + BoundaryEpsilonSeconds;
            double to = undockUT - BoundaryEpsilonSeconds;
            if (rec.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                {
                    OrbitSegment seg = rec.OrbitSegments[i];
                    if (!seg.isPredicted && Overlaps(seg.startUT, seg.endUT, from, to))
                        into.Add(seg);
                }
            }
            if (rec.TrackSections == null)
                return;
            for (int s = 0; s < rec.TrackSections.Count; s++)
            {
                List<OrbitSegment> checkpoints = rec.TrackSections[s].checkpoints;
                if (checkpoints == null)
                    continue;
                for (int i = 0; i < checkpoints.Count; i++)
                {
                    if (!checkpoints[i].isPredicted && Overlaps(checkpoints[i].startUT, checkpoints[i].endUT, from, to))
                        into.Add(checkpoints[i]);
                }
            }
        }

        // The two-body period 2 pi sqrt(a^3 / mu), the re-aim loiter compressor's formula,
        // kept local so a route's stored laps never move with that module. NaN when either input
        // is non-finite or non-positive.
        internal static double OrbitalPeriod(double semiMajorAxis, double mu)
        {
            if (!IsFinite(semiMajorAxis) || semiMajorAxis <= 0.0 || !IsFinite(mu) || mu <= 0.0)
                return double.NaN;
            return 2.0 * Math.PI * Math.Sqrt(semiMajorAxis * semiMajorAxis * semiMajorAxis / mu);
        }

        // A lookup that throws (no live game) is no answer; NaN is "unknown", left to the caller.
        internal static bool TryLookup(Func<string, double> lookup, string bodyName, out double value)
        {
            value = double.NaN;
            if (lookup == null)
                return true;
            try
            {
                value = lookup(bodyName);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool Overlaps(double aStart, double aEnd, double bStart, double bEnd)
        {
            return aEnd > bStart && aStart < bEnd;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
