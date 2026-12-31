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
        /// <summary>The recorded attitude of the last frame before the run.</summary>
        LastRecorded,
        /// <summary>The run's first placement's recorded orbital-frame rotation.</summary>
        WarpIn,
        /// <summary>The recorded attitude of the first Absolute frame after the run.</summary>
        NextRecorded,
        /// <summary>Not a coast: the recorded attitude against the path, sample by sample.</summary>
        AsRecorded,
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
        /// <summary>
        /// The recorded roll about the velocity line, read from the same source as the lead
        /// (degrees; 0 for a default lead): the angle of the vessel's top reference from
        /// radial-out, positive toward the orbital frame's +x (<see cref="GhostAttitudeAxes.RollDegrees"/>).
        /// </summary>
        public double RollDeg;
        /// <summary>True when the run ends in an Absolute frame on the run's last body (rule 3).</summary>
        public bool HasPreTurn;
        /// <summary>That frame's recorded surface-relative rotation (body-local, srfRelRotation).</summary>
        public Quaternion PreTurnSurfaceRelative;
        public string PreTurnBodyName;
        public double PreTurnUT;
        /// <summary>
        /// Set inside a stretch whose samples a re-aimed window does not draw
        /// (<see cref="GhostCoastLeadSource.AsRecorded"/>): the whole attitude at this placement in the
        /// orbital frame, in place of <see cref="Lead"/> and <see cref="RollDeg"/>. Zero elsewhere.
        /// </summary>
        public Quaternion RecordedFrameRotation;

        /// <summary>The orbital-frame rotation an aligned placement of this run shows, from the ghost's two
        /// nose-on-line rotations. Pure.</summary>
        internal Quaternion FrameRotation(Quaternion noseAlong, Quaternion noseAgainst)
            => Source == GhostCoastLeadSource.AsRecorded ? RecordedFrameRotation
                : GhostAttitudeAxes.ComposeRolledAlignedFrameRotation(Lead < 0 ? noseAgainst : noseAlong, RollDeg);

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
    /// body radius and rotation period lookups, and makes no Unity or KSP call, so xUnit
    /// drives it directly.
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
        /// <summary>
        /// An F1 taken from the next Absolute section (F0's own holds none far enough on) is at
        /// most this much after F0: over a few seconds of a burn the chord from F0 to F1 still
        /// points along the motion at F0, while a later frame would read a turned path.
        /// </summary>
        internal const double MaxNextSectionDirectionSeconds = 5.0;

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
            /// <summary>The body-fixed frames the attitude before the next run is read from: the Absolute frames, or a
            /// Relative section's body-fixed copy. Null when the stretch has none.</summary>
            public List<TrajectoryPoint> LastAttitudeFrames;
            /// <summary>Recorded, but drawn on a re-aimed window's orbits: no pre-turn into it, and a
            /// placement inside it is a run of its own.</summary>
            public bool OffPath;
        }

        private readonly List<Stretch> stretches = new List<Stretch>();
        private readonly List<OrbitSegment> segments = new List<OrbitSegment>();
        private readonly Dictionary<int, GhostCoastRun> runCache = new Dictionary<int, GhostCoastRun>();
        private readonly Func<string, double> bodyRadius;
        private readonly Func<string, double> bodyRotationPeriod;
        private readonly Vector3 noseLocal;
        private readonly ChangeKey builtFrom;
        private Reaim.ReaimedTrajectory window; // Reaim.ReaimedTrajectory.AttitudeWindowOf

        /// <summary>
        /// What a growing trajectory changes, read in O(1): the list counts and the last
        /// element's end of each list. Not <c>EndUT</c>, whose getter walks the sections and
        /// segments, while this is read on every aligned placement of every ghost every frame.
        /// </summary>
        private struct ChangeKey
        {
            public int Points;
            public int Sections;
            public int Segments;
            public int LastSectionFrames;
            public double LastPointUT;
            public double LastSectionEndUT;
            public double LastSegmentEndUT;
            public Quaternion AimedBurnTurn;

            internal static ChangeKey Of(IPlaybackTrajectory traj)
            {
                var k = new ChangeKey
                {
                    LastPointUT = double.NaN,
                    LastSectionEndUT = double.NaN,
                    LastSegmentEndUT = double.NaN,
                };
                if (traj == null)
                    return k;
                if (traj is Reaim.ReaimedTrajectory window)
                    window.TryGetAimedBurn(out _, out k.AimedBurnTurn);
                List<TrajectoryPoint> points = traj.Points;
                if (points != null && points.Count > 0)
                {
                    k.Points = points.Count;
                    k.LastPointUT = points[points.Count - 1].ut;
                }
                List<TrackSection> sections = traj.TrackSections;
                if (sections != null && sections.Count > 0)
                {
                    k.Sections = sections.Count;
                    TrackSection last = sections[sections.Count - 1];
                    k.LastSectionEndUT = last.endUT;
                    k.LastSectionFrames = last.frames?.Count ?? 0;
                }
                List<OrbitSegment> segs = traj.OrbitSegments;
                if (segs != null && segs.Count > 0)
                {
                    k.Segments = segs.Count;
                    k.LastSegmentEndUT = segs[segs.Count - 1].endUT;
                }
                return k;
            }

            internal bool SameAs(ChangeKey o)
                => AimedBurnTurn.x == o.AimedBurnTurn.x && AimedBurnTurn.y == o.AimedBurnTurn.y
                    && AimedBurnTurn.z == o.AimedBurnTurn.z && AimedBurnTurn.w == o.AimedBurnTurn.w
                    && Points == o.Points && Sections == o.Sections && Segments == o.Segments
                    && LastSectionFrames == o.LastSectionFrames
                    && LastPointUT.Equals(o.LastPointUT)
                    && LastSectionEndUT.Equals(o.LastSectionEndUT)
                    && LastSegmentEndUT.Equals(o.LastSegmentEndUT);
        }

        private GhostCoastAttitudePlan(IPlaybackTrajectory traj, Vector3 noseLocal,
            Func<string, double> bodyRadius, Func<string, double> bodyRotationPeriod)
        {
            this.noseLocal = noseLocal.sqrMagnitude > 1e-12f ? noseLocal.normalized : Vector3.up;
            this.bodyRadius = bodyRadius;
            this.bodyRotationPeriod = bodyRotationPeriod;
            builtFrom = ChangeKey.Of(traj);
        }

        internal int RunCountForTesting => stretches.Count + 1;
        internal Vector3 NoseLocal => noseLocal;

        /// <summary>
        /// Builds the plan of <paramref name="traj"/> for a ghost whose nose axis is
        /// <paramref name="noseLocal"/>. <paramref name="bodyRotationPeriod"/> gives a body's
        /// sidereal rotation period in seconds (positive infinity: the body does not rotate);
        /// rule 2a needs it, with <paramref name="bodyRadius"/>, to turn recorded body-fixed
        /// motion into the inertial motion the aligned attitude decodes against.
        /// </summary>
        internal static GhostCoastAttitudePlan Build(
            IPlaybackTrajectory traj, Vector3 noseLocal, Func<string, double> bodyRadius,
            Func<string, double> bodyRotationPeriod)
        {
            var plan = new GhostCoastAttitudePlan(traj, noseLocal, bodyRadius, bodyRotationPeriod);
            if (traj == null)
                return plan;

            Reaim.ReaimedTrajectory window = Reaim.ReaimedTrajectory.AttitudeWindowOf(traj);
            plan.window = window;
            if (window != null)
                traj = window.Inner;
            List<TrackSection> sections = window != null
                ? traj.TrackSections : Reaim.ReaimedTrajectory.SampledSectionsOf(traj);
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
                        LastAttitudeFrames = absolute ? frames
                            : s.referenceFrame == ReferenceFrame.Relative && s.bodyFixedFrames != null
                                && s.bodyFixedFrames.Count > 0 ? s.bodyFixedFrames : null,
                        OffPath = absolute && window != null && !window.PlacesOnSamplesOf(s),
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
            plan.segments.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            if (window != null)
                plan.JoinOffPathStretches();
            return plan;
        }

        /// <summary>
        /// True while <paramref name="traj"/> still has the counts and last elements this plan
        /// was built from (a live recording grows) and the ghost's nose axis is the same. O(1).
        /// </summary>
        internal bool IsCurrentFor(IPlaybackTrajectory traj, Vector3 nose)
        {
            if (traj == null)
                return false;
            Vector3 n = nose.sqrMagnitude > 1e-12f ? nose.normalized : Vector3.up;
            return (n - noseLocal).sqrMagnitude < 1e-8f && ChangeKey.Of(traj).SameAs(builtFrom);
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
            if (window != null && TryResolveOffPath(endIdx, placementUT, placementSegment.bodyName, out GhostCoastRun held))
                return held;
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

        // Sections written one after the other are one stretch: the ship is held through their joints.
        private void JoinOffPathStretches()
        {
            for (int i = stretches.Count - 1; i > 0; i--)
            {
                Stretch a = stretches[i - 1], b = stretches[i];
                if (!a.OffPath || !b.OffPath || a.Frames[0].bodyName != b.Frames[0].bodyName
                    || b.FirstUT - a.LastUT > MaxNextSectionDirectionSeconds)
                    continue;
                a.Frames = new List<TrajectoryPoint>(a.Frames);
                foreach (TrajectoryPoint p in b.Frames)
                    if (p.ut > a.LastUT)
                        a.Frames.Add(p);
                a.LastUT = Math.Max(a.LastUT, b.LastUT);
                stretches[i - 1] = a;
                stretches.RemoveAt(i);
            }
        }

        /// <summary>
        /// A placement inside a stretch the window draws on its orbits although the recording has samples
        /// there (the burn round the Sun, a course correction; the design doc's 5.5): the recorded attitude
        /// against the recorded path, turned with the burn's push on the stretch that ends in the aimed burn.
        /// It begins the pre-turn's longest lead before the first sample, held as it is there, so the ease
        /// from the coast is over before an engine lights.
        /// </summary>
        private bool TryResolveOffPath(int endIdx, double ut, string bodyName, out GhostCoastRun run)
        {
            run = default(GhostCoastRun);
            int i = endIdx > 0 && ut <= stretches[endIdx - 1].LastUT ? endIdx - 1 : endIdx;
            if (i >= stretches.Count || !stretches[i].OffPath || stretches[i].Frames[0].bodyName != bodyName)
                return false;
            Stretch s = stretches[i];
            double lead = i > 0 ? Math.Min(OffPathLeadSeconds, (s.FirstUT - stretches[i - 1].LastUT) * 0.25)
                : OffPathLeadSeconds;
            if (ut < s.FirstUT - lead || !TryFrameRotationAt(s.Frames, ut, out Quaternion held))
                return false;
            if (window.TryGetAimedBurn(s.FirstUT, s.LastUT + MaxNextSectionDirectionSeconds, out Quaternion burnTurn))
                held = TrajectoryMath.PureMultiply(burnTurn, held);
            TryFrameRotationAt(s.Frames, s.LastUT, out Quaternion last);
            run = new GhostCoastRun
            {
                Valid = true,
                StartUT = s.FirstUT - lead,
                EndUT = s.LastUT,
                Source = GhostCoastLeadSource.AsRecorded,
                Cos = TrajectoryMath.PureRotateVector(last, noseLocal).z,
                RecordedFrameRotation = TrajectoryMath.PureNormalize(held),
            };
            run.Lead = run.Cos < 0.0 ? -1 : 1;
            return true;
        }

        /// <summary>How long before an undrawn stretch its first attitude is taken up, at most, and at most a
        /// quarter of the coast before it (the pre-turn's own limits).</summary>
        internal const double OffPathLeadSeconds = 60.0;

        // The recorded attitude in the recorded orbital frame at ut, held still outside the samples.
        private bool TryFrameRotationAt(List<TrajectoryPoint> frames, double ut, out Quaternion rotation)
        {
            int lo = 0, hi = frames.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (frames[mid].ut < ut)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            int b = Math.Min(lo, frames.Count - 1), a = Math.Max(0, lo - 1);
            bool hasA = TryFrameRotationOf(frames, a, out Quaternion atA), hasB = TryFrameRotationOf(frames, b, out Quaternion atB);
            rotation = hasA ? atA : atB;
            if (hasA && hasB && frames[b].ut > frames[a].ut)
                rotation = TrajectoryMath.PureSlerp(atA, atB,
                    (float)((ut - frames[a].ut) / (frames[b].ut - frames[a].ut)));
            return hasA || hasB;
        }

        // Against the inertial motion between the samples either side of it, at least MinDirectionSeconds apart.
        private bool TryFrameRotationOf(List<TrajectoryPoint> frames, int index, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            int from = Math.Max(0, index - 1), to = Math.Min(frames.Count - 1, index + 1);
            while (frames[to].ut - frames[from].ut < MinDirectionSeconds && (from > 0 || to < frames.Count - 1))
            {
                from = Math.Max(0, from - 1);
                to = Math.Min(frames.Count - 1, to + 1);
            }
            if (!TryInertialVelocity(frames[from], frames[to], out Vector3d velocity, out _))
                return false;
            TrajectoryPoint f = frames[index];
            Vector3d p = BodyLocalPosition(f.latitude, f.longitude, f.altitude, bodyRadius(f.bodyName));
            rotation = TrajectoryMath.PureMultiply(
                TrajectoryMath.PureInverse(OrbitalFrame(velocity, p)), TrajectoryMath.PureNormalize(f.rotation));
            return true;
        }

        private static Quaternion OrbitalFrame(Vector3d velocity, Vector3d position)
            => TrajectoryMath.PureLookRotation(
                new Vector3((float)velocity.x, (float)velocity.y, (float)velocity.z),
                new Vector3((float)position.x, (float)position.y, (float)position.z));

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
                    if (!stretches[endIdx].OffPath)
                    {
                        run.HasPreTurn = true;
                        run.PreTurnSurfaceRelative = TrajectoryMath.PureNormalize(f0.rotation);
                        run.PreTurnBodyName = f0.bodyName;
                        run.PreTurnUT = f0.ut;
                    }
                    if (TryNextRecordedCos(endIdx, out double cos2a, out Vector3d velocity, out Vector3d position))
                    {
                        run.Cos = cos2a;
                        if (Math.Abs(cos2a) >= MinLeadCos)
                        {
                            run.Lead = cos2a < 0.0 ? -1 : 1;
                            run.Source = GhostCoastLeadSource.NextRecorded;
                            run.RollDeg = NextRecordedRollDegrees(TrajectoryMath.PureNormalize(f0.rotation), velocity, position);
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
                    run.RollDeg = GhostAttitudeAxes.RollDegrees(
                        TrajectoryMath.PureRotateVector(ofr, GhostAttitudeAxes.ResolveTopReference(noseLocal)));
                }
            }
            // Rule 2c: nothing after the run and no rotation on it (a looped ship drawn past its recording's
            // end until its next recording starts): the last recorded attitude before it.
            else if (endIdx > 0 && TryLastRecordedCos(endIdx - 1, first.bodyName, out double cos2c,
                    out Quaternion lastRotation, out Vector3d lastVelocity, out Vector3d lastPosition))
            {
                run.Cos = cos2c;
                if (Math.Abs(cos2c) >= MinLeadCos)
                {
                    run.Lead = cos2c < 0.0 ? -1 : 1;
                    run.Source = GhostCoastLeadSource.LastRecorded;
                    run.RollDeg = NextRecordedRollDegrees(lastRotation, lastVelocity, lastPosition);
                }
            }
            return run;
        }

        // Rule 2c's cosine: the last frame's recorded nose against the inertial motion up to it.
        private bool TryLastRecordedCos(int stretchIdx, string runBody, out double cos, out Quaternion rotation,
            out Vector3d velocity, out Vector3d position)
        {
            cos = double.NaN;
            rotation = Quaternion.identity;
            velocity = default(Vector3d);
            position = default(Vector3d);
            List<TrajectoryPoint> frames = stretches[stretchIdx].LastAttitudeFrames;
            if (frames == null || stretches[stretchIdx].OffPath)
                return false;
            TrajectoryPoint end = frames[frames.Count - 1];
            if (string.IsNullOrEmpty(end.bodyName) || end.bodyName != runBody)
                return false;
            for (int i = frames.Count - 2; i >= 0; i--)
            {
                if (end.ut - frames[i].ut < MinDirectionSeconds)
                    continue;
                if (end.ut - frames[i].ut > MaxNextSectionDirectionSeconds
                    || !TryInertialVelocity(frames[i], end, out velocity, out position))
                    return false;
                rotation = TrajectoryMath.PureNormalize(end.rotation);
                Vector3 nose = TrajectoryMath.PureRotateVector(rotation, noseLocal);
                cos = (nose.x * velocity.x + nose.y * velocity.y + nose.z * velocity.z) / velocity.magnitude;
                return !double.IsNaN(cos);
            }
            return false;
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
        /// Rule 2a's cosine: F0's recorded nose against the INERTIAL direction of motion at F0.
        /// F1 is the first frame at least <see cref="MinDirectionSeconds"/> after F0 in F0's own
        /// section, else in the next Absolute section on the same body when nothing else (a
        /// Relative stretch, an orbit segment) lies between and it is at most
        /// <see cref="MaxNextSectionDirectionSeconds"/> after F0 (older recordings close a
        /// post-warp section after two frames 0.02 s apart). The recorded frames are body-fixed,
        /// so the chord P(F1) - P(F0) is motion relative to the turning surface; the frame's own
        /// spin is added back (<see cref="SurfaceFrameVelocity"/>) because the aligned attitude
        /// decodes against the inertial velocity, and above synchronous orbit (Kerbin about
        /// 2,863 km, every Sun orbit) the surface-relative motion of a prograde orbit points
        /// backwards. A body with no usable rotation period gives no cosine (rule 2b decides).
        /// </summary>
        private bool TryNextRecordedCos(int endIdx, out double cos, out Vector3d velocity, out Vector3d position)
        {
            cos = double.NaN;
            velocity = default(Vector3d);
            position = default(Vector3d);
            List<TrajectoryPoint> frames = stretches[endIdx].Frames;
            TrajectoryPoint f0 = frames[0];
            if (!TryFindDirectionFrame(endIdx, out TrajectoryPoint f1)
                || !TryInertialVelocity(f0, f1, out velocity, out position))
                return false;
            Vector3 nose = TrajectoryMath.PureRotateVector(TrajectoryMath.PureNormalize(f0.rotation), noseLocal);
            cos = (nose.x * velocity.x + nose.y * velocity.y + nose.z * velocity.z) / velocity.magnitude;
            return !double.IsNaN(cos);
        }

        // The inertial velocity between two samples, in body-local axes, and where the first one is.
        private bool TryInertialVelocity(TrajectoryPoint f0, TrajectoryPoint f1, out Vector3d velocity, out Vector3d position)
        {
            velocity = default(Vector3d);
            position = default(Vector3d);
            if (f1.bodyName != f0.bodyName || bodyRadius == null || bodyRotationPeriod == null)
                return false;
            double radius = bodyRadius(f0.bodyName);
            if (double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0.0)
                return false;
            if (!TryAngularRate(bodyRotationPeriod(f0.bodyName), out double omega))
                return false;

            double dt = f1.ut - f0.ut;
            if (!(dt > 0.0))
                return false;
            Vector3d p0 = BodyLocalPosition(f0.latitude, f0.longitude, f0.altitude, radius);
            Vector3d p1 = BodyLocalPosition(f1.latitude, f1.longitude, f1.altitude, radius);
            Vector3d spin = SurfaceFrameVelocity((p0 + p1) * 0.5, omega);
            Vector3d v = (p1 - p0) / dt + spin;
            double vLen = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            if (!(vLen > 1e-6))
                return false;
            velocity = v;
            position = p0;
            return true;
        }

        /// <summary>
        /// Rule 2a's roll: F0's recorded top reference expressed in the orbital frame at F0,
        /// <c>LookRotation(v, P(F0))</c> in body-local axes, where <paramref name="velocity"/>
        /// is the inertial velocity the cosine was read with (spin added back). The aligned
        /// attitude decodes as <c>LookRotation(V, R) * ofr</c> with V and R in world axes, and
        /// world = <c>bodyTransform.rotation</c> * body-local turns both frames alike, so the
        /// angle is the one the decode reproduces.
        /// </summary>
        private double NextRecordedRollDegrees(Quaternion f0Rotation, Vector3d velocity, Vector3d position)
        {
            Quaternion orbitalFrame = OrbitalFrame(velocity, position);
            Vector3 topBodyLocal = TrajectoryMath.PureRotateVector(
                f0Rotation, GhostAttitudeAxes.ResolveTopReference(noseLocal));
            return GhostAttitudeAxes.RollDegrees(
                TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(orbitalFrame), topBodyLocal));
        }

        private bool TryFindDirectionFrame(int endIdx, out TrajectoryPoint f1)
        {
            List<TrajectoryPoint> frames = stretches[endIdx].Frames;
            TrajectoryPoint f0 = frames[0];
            for (int i = 1; i < frames.Count; i++)
            {
                if (frames[i].ut - f0.ut >= MinDirectionSeconds)
                {
                    f1 = frames[i];
                    return true;
                }
            }
            f1 = default(TrajectoryPoint);
            if (endIdx + 1 >= stretches.Count || stretches[endIdx + 1].Kind != StretchKind.Absolute)
                return false;
            List<TrajectoryPoint> next = stretches[endIdx + 1].Frames;
            for (int i = 0; i < next.Count; i++)
            {
                double dt = next[i].ut - f0.ut;
                if (dt < MinDirectionSeconds)
                    continue;
                if (dt > MaxNextSectionDirectionSeconds || next[i].bodyName != f0.bodyName
                    || HasSegmentBetween(f0.ut, next[i].ut))
                    return false;
                f1 = next[i];
                return true;
            }
            return false;
        }

        // An orbit segment between F0 and F1 is a coast: the chord across it is not the motion at F0.
        private bool HasSegmentBetween(double fromUT, double toUT)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i].startUT < toUT && segments[i].endUT > fromUT)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// A body's spin rate (rad/s) from its sidereal rotation period: positive infinity is a
        /// body that does not rotate (rate 0); a lookup miss (NaN), zero, a negative or a
        /// negative-infinite period is unusable.
        /// </summary>
        internal static bool TryAngularRate(double rotationPeriodSeconds, out double omega)
        {
            omega = 0.0;
            if (double.IsPositiveInfinity(rotationPeriodSeconds))
                return true;
            if (double.IsNaN(rotationPeriodSeconds) || double.IsInfinity(rotationPeriodSeconds)
                || rotationPeriodSeconds <= 0.0)
                return false;
            omega = 2.0 * Math.PI / rotationPeriodSeconds;
            return true;
        }

        /// <summary>
        /// The inertial velocity of a point fixed to the body's surface at body-local position
        /// <paramref name="p"/> (body-local axes, y the spin axis), for a spin rate
        /// <paramref name="omega"/> in rad/s: <c>omega * (-p.z, 0, p.x)</c>, the direction of
        /// increasing longitude (east). Stock, decompiled KSP 1.12.5: <c>CelestialBody</c> sets
        /// <c>angularVelocity = Vector3d.down * (2 pi / rotationPeriod)</c>,
        /// <c>getRFrmVel(worldPos) = Vector3d.Cross(angularVelocity, worldPos - position)</c>
        /// (standard component cross product), <c>Vessel.srf_velocity = orbit.GetVel() -
        /// getRFrmVelOrbit(orbit)</c> and <c>Vessel.east = getRFrmVel(CoM).normalized</c>.
        /// <c>Cross((0, -w, 0), p) = w * (-p.z, 0, p.x)</c>, and the body rotation is about that
        /// same axis, so the result holds in the body-local frame too.
        /// </summary>
        internal static Vector3d SurfaceFrameVelocity(Vector3d p, double omega)
            => new Vector3d(-omega * p.z, 0.0, omega * p.x);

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
                case GhostCoastLeadSource.LastRecorded: return "last-recorded";
                case GhostCoastLeadSource.AsRecorded: return "as-recorded";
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
