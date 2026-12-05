using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where a coast run's leading end was read from (design-ghost-attitude-seams.md 5.1 rule 2).</summary>
    internal enum GhostCoastLeadSource
    {
        /// <summary>Nothing in the recording says which end leads: engines behind.</summary>
        Default,
        /// <summary>The run's first placement's recorded orbital-frame rotation.</summary>
        WarpIn,
        /// <summary>The recorded attitude of the first Absolute frame after the run.</summary>
        NextRecorded,
    }

    /// <summary>
    /// One coast run of a trajectory as the aligned display reads it: a maximal stretch of
    /// aligned placements between two physics stretches, the end of the ship that leads along
    /// it, and the recorded attitude the run ends in (the pre-turn target) when there is one.
    /// </summary>
    internal struct GhostCoastRun
    {
        public bool Valid;
        /// <summary>The last physics frame before the run; negative infinity at the recording start.</summary>
        public double StartUT;
        /// <summary>The first physics frame after the run; positive infinity when the run is open.</summary>
        public double EndUT;
        /// <summary>+1: nose along the velocity (engines behind); -1: nose against it (engines ahead).</summary>
        public int Lead;
        public GhostCoastLeadSource Source;
        /// <summary>The cosine the lead was read from; the last one examined for a default lead; NaN when none.</summary>
        public double Cos;
        /// <summary>True when the run ends in an Absolute frame on the run's last body (rule 3).</summary>
        public bool HasPreTurn;
        /// <summary>That frame's recorded surface-relative rotation (body-local, srfRelRotation).</summary>
        public Quaternion PreTurnSurfaceRelative;
        public string PreTurnBodyName;
        public double PreTurnUT;

        internal static GhostCoastRun DefaultRun()
        {
            return new GhostCoastRun
            {
                Valid = true,
                StartUT = double.NaN,
                EndUT = double.PositiveInfinity,
                Lead = 1,
                Source = GhostCoastLeadSource.Default,
                Cos = double.NaN,
            };
        }
    }

    /// <summary>
    /// The facts one aligned placement hands to the final writer: its coast run, the orbit
    /// segment it was placed on, and the pre-turn target already in the placement body's
    /// body-fixed frame (a loop cycle's longitude shift applied).
    /// </summary>
    internal struct GhostCoastPlacement
    {
        public GhostCoastRun Run;
        public double SegmentStartUT;
        public Quaternion PreTurnTargetBodyFixed;

        internal bool Has => Run.Valid;
    }

    /// <summary>
    /// The coast attitude plan of one trajectory (design-ghost-attitude-seams.md 5): splits
    /// the trajectory into coast runs at its physics stretches and reads, once per run, which
    /// end of the ship leads. Pure: it reads the trajectory's sections, frames and segments and
    /// a body radius lookup, and makes no Unity or KSP call, so xUnit drives it directly.
    /// </summary>
    internal sealed class GhostCoastAttitudePlan
    {
        /// <summary>
        /// A recorded attitude closer than this cosine to the perpendicular of the path does
        /// not say which end leads (about 72 deg off the line).
        /// </summary>
        internal const double MinLeadCos = 0.3;
        /// <summary>F1, the frame that gives the direction of motion, is at least this much after F0.</summary>
        internal const double MinDirectionSeconds = 0.05;

        private enum StretchKind
        {
            Absolute,
            /// <summary>Relative frames, a Predicted section or flat points: ends a run, says nothing.</summary>
            Opaque,
        }

        private struct Stretch
        {
            public double FirstUT;
            public double LastUT;
            public StretchKind Kind;
            public List<TrajectoryPoint> Frames;
        }

        private readonly List<Stretch> stretches = new List<Stretch>();
        private readonly List<OrbitSegment> segments = new List<OrbitSegment>();
        private readonly Dictionary<int, GhostCoastRun> runCache = new Dictionary<int, GhostCoastRun>();
        private readonly Func<string, double> bodyRadius;
        private readonly Vector3 noseLocal;

        private readonly int pointCount;
        private readonly int sectionCount;
        private readonly int segmentCount;
        private readonly double endUT;

        private GhostCoastAttitudePlan(IPlaybackTrajectory traj, Vector3 noseLocal, Func<string, double> bodyRadius)
        {
            this.noseLocal = noseLocal.sqrMagnitude > 1e-12f ? noseLocal.normalized : Vector3.up;
            this.bodyRadius = bodyRadius;
            pointCount = traj?.Points?.Count ?? 0;
            sectionCount = traj?.TrackSections?.Count ?? 0;
            segmentCount = traj?.OrbitSegments?.Count ?? 0;
            endUT = traj != null ? traj.EndUT : double.NaN;
        }

        internal int RunCountForTesting => stretches.Count + 1;
        internal Vector3 NoseLocal => noseLocal;

        /// <summary>Builds the plan of <paramref name="traj"/> for a ghost whose nose axis is <paramref name="noseLocal"/>.</summary>
        internal static GhostCoastAttitudePlan Build(
            IPlaybackTrajectory traj, Vector3 noseLocal, Func<string, double> bodyRadius)
        {
            var plan = new GhostCoastAttitudePlan(traj, noseLocal, bodyRadius);
            if (traj == null)
                return plan;

            List<TrackSection> sections = traj.TrackSections;
            if (sections != null && sections.Count > 0)
            {
                for (int i = 0; i < sections.Count; i++)
                {
                    TrackSection s = sections[i];
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                    {
                        if (s.checkpoints != null)
                            plan.segments.AddRange(s.checkpoints);
                        continue;
                    }
                    List<TrajectoryPoint> frames = s.frames;
                    if ((frames == null || frames.Count == 0) && s.referenceFrame == ReferenceFrame.Relative)
                        frames = s.bodyFixedFrames;
                    if (frames == null || frames.Count == 0)
                        continue;
                    bool absolute = s.referenceFrame == ReferenceFrame.Absolute
                        && s.source != TrackSectionSource.Predicted
                        && ReferenceEquals(frames, s.frames);
                    plan.stretches.Add(new Stretch
                    {
                        FirstUT = frames[0].ut,
                        LastUT = frames[frames.Count - 1].ut,
                        Kind = absolute ? StretchKind.Absolute : StretchKind.Opaque,
                        Frames = absolute ? frames : null,
                    });
                }
            }
            else if (traj.Points != null && traj.Points.Count > 0)
            {
                // A recording without sections: its flat points end runs, but with no section
                // frame to say how to read them, none of them gives a lead or a pre-turn.
                plan.stretches.Add(new Stretch
                {
                    FirstUT = traj.Points[0].ut,
                    LastUT = traj.Points[traj.Points.Count - 1].ut,
                    Kind = StretchKind.Opaque,
                });
            }

            if (traj.OrbitSegments != null)
                plan.segments.AddRange(traj.OrbitSegments);

            plan.stretches.Sort((a, b) => a.FirstUT.CompareTo(b.FirstUT));
            plan.segments.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            return plan;
        }

        /// <summary>
        /// True while <paramref name="traj"/> still has the counts and end UT this plan was built
        /// from (a live recording grows) and the ghost's nose axis is the same.
        /// </summary>
        internal bool IsCurrentFor(IPlaybackTrajectory traj, Vector3 nose)
        {
            if (traj == null)
                return false;
            Vector3 n = nose.sqrMagnitude > 1e-12f ? nose.normalized : Vector3.up;
            return (traj.Points?.Count ?? 0) == pointCount
                && (traj.TrackSections?.Count ?? 0) == sectionCount
                && (traj.OrbitSegments?.Count ?? 0) == segmentCount
                && traj.EndUT.Equals(endUT)
                && (n - noseLocal).sqrMagnitude < 1e-8f;
        }

        /// <summary>
        /// The coast run an aligned placement at <paramref name="placementUT"/> on
        /// <paramref name="placementSegment"/> belongs to. A run with no orbit segment of the
        /// trajectory (a continuation coast past the end) reads its warp-in lead from the
        /// placement's own segment.
        /// </summary>
        internal GhostCoastRun Resolve(double placementUT, OrbitSegment placementSegment)
        {
            int endIdx = FindRunEndIndex(placementUT);
            if (!runCache.TryGetValue(endIdx, out GhostCoastRun run))
            {
                run = BuildRun(endIdx, null);
                runCache[endIdx] = run;
            }
            if (run.Valid)
                return run;
            // No orbit segment of the trajectory lies in this run: decide on the placement's.
            return BuildRun(endIdx, placementSegment);
        }

        private int FindRunEndIndex(double placementUT)
        {
            // The first physics stretch at or after the placement ends its run.
            int lo = 0, hi = stretches.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (stretches[mid].FirstUT < placementUT)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }

        /// <summary>
        /// Reads one run's lead. With no trajectory segment in the run and no
        /// <paramref name="fallbackSegment"/>, returns an invalid run (the caller retries with
        /// the placement's segment, which is not cached).
        /// </summary>
        private GhostCoastRun BuildRun(int endIdx, OrbitSegment? fallbackSegment)
        {
            double runStart = endIdx > 0 ? stretches[endIdx - 1].LastUT : double.NegativeInfinity;
            double runEnd = endIdx < stretches.Count ? stretches[endIdx].FirstUT : double.PositiveInfinity;

            bool haveSegments = TryFindRunSegments(runStart, runEnd, out OrbitSegment first, out OrbitSegment last);
            if (!haveSegments)
            {
                if (!fallbackSegment.HasValue)
                    return default(GhostCoastRun);
                first = fallbackSegment.Value;
                last = fallbackSegment.Value;
            }

            var run = new GhostCoastRun
            {
                Valid = true,
                StartUT = runStart,
                EndUT = runEnd,
                Lead = 1,
                Source = GhostCoastLeadSource.Default,
                Cos = double.NaN,
            };

            // Rule 2a and the pre-turn: the Absolute frame that ends the run, on the run's last body.
            if (endIdx < stretches.Count && stretches[endIdx].Kind == StretchKind.Absolute)
            {
                List<TrajectoryPoint> frames = stretches[endIdx].Frames;
                TrajectoryPoint f0 = frames[0];
                if (!string.IsNullOrEmpty(f0.bodyName) && f0.bodyName == last.bodyName)
                {
                    run.HasPreTurn = true;
                    run.PreTurnSurfaceRelative = TrajectoryMath.PureNormalize(f0.rotation);
                    run.PreTurnBodyName = f0.bodyName;
                    run.PreTurnUT = f0.ut;
                    if (TryNextRecordedCos(frames, out double cos2a))
                    {
                        run.Cos = cos2a;
                        if (Math.Abs(cos2a) >= MinLeadCos)
                        {
                            run.Lead = cos2a < 0.0 ? -1 : 1;
                            run.Source = GhostCoastLeadSource.NextRecorded;
                            return run;
                        }
                    }
                }
            }

            // Rule 2b: the run's first placement's recorded orbital-frame rotation (+z = velocity).
            if (TrajectoryMath.HasOrbitalFrameRotation(first))
            {
                Quaternion ofr = TrajectoryMath.PureNormalize(first.orbitalFrameRotation);
                double cos2b = TrajectoryMath.PureRotateVector(ofr, noseLocal).z;
                run.Cos = cos2b;
                if (Math.Abs(cos2b) >= MinLeadCos)
                {
                    run.Lead = cos2b < 0.0 ? -1 : 1;
                    run.Source = GhostCoastLeadSource.WarpIn;
                }
            }
            return run;
        }

        private bool TryFindRunSegments(double runStart, double runEnd, out OrbitSegment first, out OrbitSegment last)
        {
            first = default(OrbitSegment);
            last = default(OrbitSegment);
            bool found = false;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment s = segments[i];
                if (s.endUT <= runStart || s.startUT >= runEnd)
                    continue;
                if (!found)
                    first = s;
                last = s;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// Rule 2a's cosine: F0's recorded nose against the surface-relative direction of motion
        /// from F0 to the first frame at least <see cref="MinDirectionSeconds"/> later.
        /// </summary>
        private bool TryNextRecordedCos(List<TrajectoryPoint> frames, out double cos)
        {
            cos = double.NaN;
            TrajectoryPoint f0 = frames[0];
            int f1Index = -1;
            for (int i = 1; i < frames.Count; i++)
            {
                if (frames[i].ut - f0.ut >= MinDirectionSeconds)
                {
                    f1Index = i;
                    break;
                }
            }
            if (f1Index < 0)
                return false;
            TrajectoryPoint f1 = frames[f1Index];
            if (f1.bodyName != f0.bodyName || bodyRadius == null)
                return false;
            double radius = bodyRadius(f0.bodyName);
            if (double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0.0)
                return false;

            Vector3d p0 = BodyLocalPosition(f0.latitude, f0.longitude, f0.altitude, radius);
            Vector3d p1 = BodyLocalPosition(f1.latitude, f1.longitude, f1.altitude, radius);
            Vector3d d = p1 - p0;
            double dLen = Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
            if (!(dLen > 1e-6))
                return false;
            Quaternion rot = TrajectoryMath.PureNormalize(f0.rotation);
            Vector3 nose = TrajectoryMath.PureRotateVector(rot, noseLocal);
            cos = (nose.x * d.x + nose.y * d.y + nose.z * d.z) / dLen;
            return !double.IsNaN(cos);
        }

        /// <summary>
        /// The body-local Cartesian position of a recorded frame, in the frame
        /// <c>srfRelRotation</c> lives in (<c>Inverse(bodyTransform.rotation) * world</c>).
        /// Stock, decompiled KSP 1.12.5: <c>CelestialBody.GetRelSurfaceNVector(lat, lon)</c> is
        /// <c>Planetarium.SphericalVector(lat, lon).xzy</c> =
        /// <c>(cos lat cos lon, sin lat, cos lat sin lon)</c>, and
        /// <c>GetWorldSurfacePosition = BodyFrame.LocalToWorld(rel.xzy).xzy + position</c> with
        /// <c>bodyTransform.rotation = BodyFrame.Rotation.swizzle</c>, so world minus the body's
        /// position is <c>bodyTransform.rotation * GetRelSurfacePosition(lat, lon, alt)</c>.
        /// Not <c>TrajectoryMath.BoundaryFrame</c>'s Cartesian, whose polar axis is z.
        /// </summary>
        internal static Vector3d BodyLocalPosition(double latDeg, double lonDeg, double altMeters, double radius)
        {
            double lat = latDeg * (Math.PI / 180.0);
            double lon = lonDeg * (Math.PI / 180.0);
            double r = radius + altMeters;
            double cosLat = Math.Cos(lat);
            return new Vector3d(r * cosLat * Math.Cos(lon), r * Math.Sin(lat), r * cosLat * Math.Sin(lon));
        }

        internal static string LeadToken(int lead) => lead < 0 ? "engines-ahead" : "engines-behind";

        internal static string SourceToken(GhostCoastLeadSource source)
        {
            switch (source)
            {
                case GhostCoastLeadSource.NextRecorded: return "next-recorded";
                case GhostCoastLeadSource.WarpIn: return "warp-in";
                default: return "default";
            }
        }

        /// <summary>The run's bounds as the log prints them: <c>[start,end]</c>, <c>open</c> for no end.</summary>
        internal static string FormatRunBounds(GhostCoastRun run)
        {
            string start = double.IsNaN(run.StartUT)
                ? "unknown"
                : double.IsNegativeInfinity(run.StartUT)
                    ? "start"
                    : run.StartUT.ToString("F1", CultureInfo.InvariantCulture);
            string end = double.IsInfinity(run.EndUT) || double.IsNaN(run.EndUT)
                ? "open"
                : run.EndUT.ToString("F1", CultureInfo.InvariantCulture);
            return "[" + start + "," + end + "]";
        }

        internal static string FormatCos(double cos)
            => double.IsNaN(cos) ? "n/a" : cos.ToString("F2", CultureInfo.InvariantCulture);
    }
}
